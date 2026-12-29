using static Nucleo.Idioma;
// Receptor de AirPlay (só a imagem da tela). O protocolo segue o UxPlay (GPLv3), reescrito em C#.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Netimobiledevice.Plist;
using Nucleo.Espelho;

namespace Nucleo.AirPlay;

/// <summary>
/// Faz o PC receber o Espelhamento de Tela do iPhone. Nada é instalado: o iPhone manda a imagem pela rede
/// (Wi-Fi, ou o cabo com o Acesso Pessoal ligado). O som não é tocado.
/// </summary>
[SupportedOSPlatform("windows10.0.18362")]
public sealed class ReceptorAirPlay : IFonteVideo
{
    private const string Versao = "220.68", ModeloTv = "AppleTV3,2";
    private const uint Recursos = 0x5A7FFEE6;
    private const int MaxCorpo = 1 << 20, MaxQuadro = 16 << 20;

    private readonly CancellationTokenSource _fim = new();
    private readonly Channel<QuadroVideo> _quadros = Channel.CreateUnbounded<QuadroVideo>();
    private readonly TcpListener _rtsp;
    private readonly byte[] _semente, _publica;
    private readonly string _id, _pi;
    private readonly object _trava = new();
    private Anuncio? _anuncio;
    private Sessao? _ativa;
    private string? _aviso;

    private readonly string? _registro;
    private readonly Stopwatch _tempo = Stopwatch.StartNew();

    public string Nome { get; }
    public int Porta => ((IPEndPoint)_rtsp.LocalEndpoint).Port;
    public ChannelReader<QuadroVideo> Quadros => _quadros.Reader;
    public bool H264 => true;
    public string? Aviso
    {
        get
        {
            var a = _aviso;
            if (SoLocal || a == null || _conectou || _ativa != null) return a;
            if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())
                return T("Este PC está sem rede. Conecte-o ao mesmo Wi-Fi do iPhone, ou ligue o iPhone pelo cabo com o Acesso Pessoal ligado.", "This PC has no network. Connect it to the same Wi-Fi as the iPhone, or plug in the iPhone with Personal Hotspot turned on.");
            return _tempo.Elapsed.TotalSeconds < 45 ? a : a + "\n\n" + T("Não apareceu na lista, ou fica em \"conectando\"? Wi-Fi de hotel, empresa e rede de visitantes costuma separar os aparelhos. VPN e antivírus também podem barrar. Nesses casos, use o cabo com o Acesso Pessoal.", "Not in the list, or stuck on \"connecting\"? Hotel, office and guest Wi-Fi often keep devices apart. A VPN or antivirus can also block it. In those cases, use the cable with Personal Hotspot.");
        }
    }
    private volatile bool _conectou;

    private string Espera => T($"No iPhone, abra a Central de Controle, toque em Espelhamento de Tela e escolha \"{Nome}\".\n\nO iPhone e o PC precisam estar no mesmo Wi-Fi, ou ligados pelo cabo com o Acesso Pessoal do iPhone ligado.", $"On your iPhone, open Control Center, tap Screen Mirroring and choose \"{Nome}\".\n\nThe iPhone and the PC must be on the same Wi-Fi, or connected by cable with Personal Hotspot turned on.");

    /// <param name="soLocal">Só para testes: escuta apenas neste PC e não anuncia na rede.</param>
    /// <param name="registro">Arquivo de texto com as etapas da última conexão, para achar defeitos. Não guarda imagem nem chaves.</param>
    public ReceptorAirPlay(bool soLocal = false, string? registro = null)
    {
        _registro = registro;
        try { if (registro != null) File.WriteAllText(registro, $"{DateTime.Now:g}\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _registro = null; }
        Nome = T("Gerenciador ", "Ultimate Dump ") + Environment.MachineName;
        // Sempre a mesma identidade neste PC, para o iPhone reconhecê-lo. Não é segredo: não há senha no pareamento.
        _semente = SHA256.HashData(Encoding.UTF8.GetBytes("GerenciadorIPhone:AirPlay:" + Environment.MachineName));
        _publica = Curvas.Ed25519Publica(_semente);
        var mac = _publica[..6];
        mac[0] = (byte)(mac[0] & 0xFC | 2);
        _id = string.Join(":", mac.Select(b => b.ToString("X2")));
        _pi = new Guid(_semente.AsSpan(0, 16)).ToString(); // um por PC: dois iguais na mesma rede confundem o iPhone
        _rtsp = Escutar(soLocal);
        SoLocal = soLocal;
        _aviso = Espera;
        try
        {
            if (!soLocal) _anuncio = new Anuncio(
                ($"{Nome}._airplay._tcp.local", (ushort)Porta, TextoAirPlay()),
                ($"{Convert.ToHexString(mac)}@{Nome}._raop._tcp.local", (ushort)Porta, TextoRaop()));
        }
        catch { _rtsp.Stop(); throw; }
        _ = AceitarAsync();
    }

    private bool SoLocal { get; }

    private void Anotar(string texto)
    {
        Debug.WriteLine($"AirPlay: {texto}");
        if (_registro == null) return;
        try { lock (_registro) File.AppendAllText(_registro, $"[{_tempo.Elapsed.TotalSeconds:0.000}] {texto}\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static TcpListener Escutar(bool soLocal)
    {
        var l = soLocal ? new TcpListener(IPAddress.Loopback, 0) : Socket.OSSupportsIPv6 ? TcpListener.Create(0) : new TcpListener(IPAddress.Any, 0); // Create atende IPv4 e IPv6
        l.Start();
        return l;
    }

    private Socket AbrirUdp()
    {
        var s = SoLocal ? new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) : new Socket(SocketType.Dgram, ProtocolType.Udp);
        s.Bind(new IPEndPoint(SoLocal ? IPAddress.Loopback : Socket.OSSupportsIPv6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
        return s;
    }

    private (string, string)[] TextoAirPlay() =>
    [
        ("deviceid", _id), ("features", $"0x{Recursos:X},0x0"), ("pw", "false"), ("flags", "0x4"), ("model", ModeloTv),
        ("pk", Convert.ToHexStringLower(_publica)), ("pi", _pi), ("srcvers", Versao), ("vv", "2"),
    ];

    private (string, string)[] TextoRaop() =>
    [
        ("ch", "2"), ("cn", "0,1,2,3"), ("da", "true"), ("et", "0,3,5"), ("vv", "2"), ("ft", $"0x{Recursos:X},0x0"), ("am", ModeloTv),
        ("md", "0,1,2"), ("rhd", "5.6.0.0"), ("pw", "false"), ("sr", "44100"), ("ss", "16"), ("sv", "false"), ("tp", "UDP"),
        ("txtvers", "1"), ("sf", "0x4"), ("vs", Versao), ("vn", "65537"), ("pk", Convert.ToHexStringLower(_publica)),
    ];

    private async Task AceitarAsync()
    {
        try
        {
            while (true)
            {
                var c = await _rtsp.AcceptTcpClientAsync(_fim.Token);
                _ = AtenderAsync(c);
            }
        }
        catch (Exception e) { _quadros.Writer.TryComplete(_fim.IsCancellationRequested ? null : e); }
    }

    private async Task AtenderAsync(TcpClient c)
    {
        using var s = new Sessao(this, c);
        Anotar($"{s.Id}: ligação de {s.Remoto}");
        try { await s.RodarAsync(); Anotar($"{s.Id}: fechada"); }
        catch (Exception e) { Anotar($"{s.Id}: caiu: {e.GetType().Name}: {e.Message}"); } // um pedido ruim só derruba a ligação dele
        finally
        {
            lock (_trava) if (_ativa == s) { _ativa = null; _aviso = Espera; }
        }
    }

    /// <summary>Um iPhone por vez. O mesmo aparelho pode voltar e tomar o lugar da ligação antiga.</summary>
    private bool Assumir(Sessao s)
    {
        lock (_trava)
        {
            if (_ativa != null && _ativa != s && !_ativa.Remoto.Equals(s.Remoto)) return false;
            if (_ativa != s) _ativa?.Dispose();
            _ativa = s;
            _conectou = true;
            return true;
        }
    }

    private void Avisar(Sessao s, string? texto) { lock (_trava) if (_ativa == s) _aviso = texto ?? Espera; }

    private void Entregar(Sessao s, QuadroVideo q)
    {
        lock (_trava)
        {
            if (_ativa != s) return;
            _aviso = null;
            _quadros.Writer.TryWrite(q);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _fim.CancelAsync();
        lock (_trava) _ativa?.Dispose();
        _rtsp.Stop();
        await Task.Run(() => _anuncio?.Dispose());
        _quadros.Writer.TryComplete();
    }

    /// <summary>Uma ligação de controle do iPhone: pareamento, chaves e pedido de vídeo.</summary>
    private sealed class Sessao : IDisposable
    {
        private readonly ReceptorAirPlay _dono;
        private readonly TcpClient _tcp;
        private readonly Stream _canal;
        private readonly CancellationTokenSource _fim;
        private readonly List<IDisposable> _abertos = [];
        private byte[]? _comum, _minha, _dele, _assinaturaDele, _mensagemFp, _chave;
        private TcpListener? _video;
        private int _fechada;

        private static int _contagem;
        public int Id { get; } = Interlocked.Increment(ref _contagem);
        public IPAddress Remoto { get; }

        public Sessao(ReceptorAirPlay dono, TcpClient c)
        {
            (_dono, _tcp) = (dono, c);
            c.NoDelay = true;
            _canal = c.GetStream();
            Remoto = ((IPEndPoint)c.Client.RemoteEndPoint!).Address;
            _fim = CancellationTokenSource.CreateLinkedTokenSource(dono._fim.Token);
        }

        private sealed record Pedido(string Metodo, string Url, string Protocolo, Dictionary<string, string> Campos, byte[] Corpo)
        {
            public DictionaryNode? Plist => Corpo.Length > 8 && Corpo.AsSpan(0, 6).SequenceEqual("bplist"u8) ? PlistBinario.Ler(Corpo) as DictionaryNode : null;
        }

        private sealed class Resposta
        {
            public int Codigo = 200;
            public string Frase = "OK", Tipo = "application/octet-stream";
            public byte[] Corpo = [];
            public List<(string, string)> Campos = [];
            public bool Fechar;
            public void Falhar(int codigo, string frase) => (Codigo, Frase) = (codigo, frase);
            public void Plist(DictionaryNode d) => (Tipo, Corpo) = ("application/x-apple-binary-plist", PropertyList.SaveAsByteArray(d, PlistFormat.Binary));
        }

        public async Task RodarAsync()
        {
            var leitor = new BufferedStream(_canal, 16384);
            while (await LerAsync(leitor) is { } p)
            {
                var r = new Resposta();
                Atender(p, r);
                if (p.Url != "/feedback") _dono.Anotar($"{Id}: {p.Metodo} {p.Url.Split('?')[0]} ({p.Corpo.Length} bytes{(p.Campos.TryGetValue("User-Agent", out var ua) ? $", {ua}" : "")}) -> {r.Codigo}, {r.Corpo.Length} bytes");
                var t = new StringBuilder($"{p.Protocolo} {r.Codigo} {r.Frase}\r\nContent-Length: {r.Corpo.Length}\r\n");
                if (p.Campos.TryGetValue("CSeq", out var cseq)) t.Append($"CSeq: {cseq}\r\n");
                t.Append($"Server: AirTunes/{Versao}\r\n");
                foreach (var (k, v) in r.Campos) t.Append($"{k}: {v}\r\n");
                if (r.Corpo.Length > 0) t.Append($"Content-Type: {r.Tipo}\r\n");
                await _canal.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(t.Append("\r\n").ToString()), .. r.Corpo], _fim.Token);
                if (r.Fechar) return;
            }
        }

        private async Task<Pedido?> LerAsync(Stream s)
        {
            // O iPhone manda um sinal de vida a cada 2 s durante o espelhamento.
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(_fim.Token);
            limite.CancelAfter(TimeSpan.FromSeconds(30));
            var cab = new List<byte>(1024);
            var um = new byte[1];
            while (cab.Count < 4 || cab[^1] != 10 || cab[^2] != 13 || cab[^3] != 10)
            {
                if (await s.ReadAsync(um, limite.Token) == 0) return null;
                cab.Add(um[0]);
                if (cab.Count > 16384) throw new InvalidDataException("Cabeçalho grande demais.");
            }
            var linhas = Encoding.ASCII.GetString([.. cab]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            if (linhas.Length == 0 || linhas[0].Split(' ') is not [var metodo, var url, var protocolo] || protocolo is not ("RTSP/1.0" or "HTTP/1.1"))
                throw new InvalidDataException("Pedido fora do padrão.");
            var campos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in linhas.Skip(1)) if (l.IndexOf(':') is > 0 and var i) campos[l[..i]] = l[(i + 1)..].Trim();
            int n = campos.TryGetValue("Content-Length", out var tam) ? int.Parse(tam) : 0;
            if (n is < 0 or > MaxCorpo) throw new InvalidDataException("Pedido grande demais.");
            var corpo = new byte[n];
            await s.ReadExactlyAsync(corpo, limite.Token);
            return new(metodo, url, protocolo, campos, corpo);
        }

        private void Atender(Pedido p, Resposta r)
        {
            if (p.Protocolo != "RTSP/1.0") { r.Falhar(404, "Not Found"); return; } // vídeo por link (YouTube etc.): não atendemos
            if (p.Metodo != "RECORD") r.Campos.Add(("Audio-Jack-Status", "connected; type=digital"));
            switch (p.Metodo, p.Url)
            {
                case ("GET", var u) when u.StartsWith("/info"): Info(p, r); break;
                case ("POST", "/pair-setup") when p.Corpo.Length == 32: r.Corpo = _dono._publica; break;
                case ("POST", "/pair-verify"): Verificar(p.Corpo, r); break;
                case ("POST", "/fp-setup"): FpSetup(p.Corpo, r); break;
                case ("POST", "/feedback" or "/audioMode"): break;
                case ("OPTIONS", _): r.Campos.Add(("Public", "SETUP, RECORD, FLUSH, TEARDOWN, OPTIONS, GET_PARAMETER, SET_PARAMETER")); break;
                case ("SETUP", _): Preparar(p, r); break;
                case ("GET_PARAMETER", _) when Encoding.ASCII.GetString(p.Corpo).StartsWith("volume"):
                    (r.Tipo, r.Corpo) = ("text/parameters", "volume: 0.0\r\n"u8.ToArray()); break;
                case ("RECORD", _): r.Campos.AddRange([("Audio-Latency", "0"), ("Audio-Jack-Status", "connected; type=analog")]); break;
                case ("SET_PARAMETER" or "GET_PARAMETER" or "FLUSH", _): break;
                case ("TEARDOWN", _): Encerrar(p, r); break;
                default: r.Falhar(501, "Not Implemented"); break;
            }
        }

        private void Info(Pedido p, Resposta r)
        {
            static byte[] Txt((string K, string V)[] t) => [.. t.SelectMany(x => Encoding.UTF8.GetBytes($"{x.K}={x.V}") is var b ? (byte[])[(byte)b.Length, .. b] : [])];
            if (p.Plist is { } q)
            {
                var so = new DictionaryNode();
                var pedido = q.TryGetValue("qualifier", out var l) && l is ArrayNode { Count: > 0 } a ? (a[0] as StringNode)?.Value : null;
                if (pedido == "txtAirPlay") so.Add(pedido, new DataNode(Txt(_dono.TextoAirPlay())));
                if (pedido == "txtRAOP") so.Add(pedido, new DataNode(Txt(_dono.TextoRaop())));
                r.Plist(so);
                return;
            }
            DictionaryNode Som(int tipo, bool formatos)
            {
                var d = new DictionaryNode { { "type", new IntegerNode(tipo) } };
                if (formatos) { d.Add("audioInputFormats", new IntegerNode(0x3fffffc)); d.Add("audioOutputFormats", new IntegerNode(0x3fffffc)); }
                else { d.Add("audioType", new StringNode("default")); d.Add("inputLatencyMicros", new IntegerNode(0)); d.Add("outputLatencyMicros", new BooleanNode(false)); }
                return d;
            }
            var tela = new DictionaryNode
            {
                { "uuid", new StringNode("e0ff8a27-6738-3d56-8a16-cc53aacee925") }, { "widthPhysical", new IntegerNode(0) }, { "heightPhysical", new IntegerNode(0) },
                { "width", new IntegerNode(1920) }, { "height", new IntegerNode(1080) }, { "widthPixels", new IntegerNode(1920) }, { "heightPixels", new IntegerNode(1080) },
                { "rotation", new BooleanNode(false) }, { "refreshRate", new RealNode(1.0 / 60) }, { "maxFPS", new IntegerNode(60) },
                { "overscanned", new BooleanNode(false) }, { "features", new IntegerNode(14) },
            };
            r.Plist(new DictionaryNode
            {
                { "deviceID", new StringNode(_dono._id) }, { "macAddress", new StringNode(_dono._id) }, { "pk", new DataNode(_dono._publica) },
                { "features", new IntegerNode((ulong)Recursos) }, { "name", new StringNode(_dono.Nome) }, { "pi", new StringNode(_dono._pi) }, { "vv", new IntegerNode(2) },
                { "statusFlags", new IntegerNode(68) }, { "keepAliveLowPower", new BooleanNode(true) }, { "sourceVersion", new StringNode(Versao) },
                { "keepAliveSendStatsAsBody", new BooleanNode(true) }, { "model", new StringNode(ModeloTv) }, { "initialVolume", new RealNode(0) },
                { "audioLatencies", new ArrayNode { Som(100, false), Som(101, false) } }, { "audioFormats", new ArrayNode { Som(100, true), Som(101, true) } },
                { "displays", new ArrayNode { tela } },
            });
        }

        private AesCtr CifraDoPareamento() => new(
            SHA512.HashData([.. "Pair-Verify-AES-Key"u8, .. _comum!]).AsSpan(0, 16), SHA512.HashData([.. "Pair-Verify-AES-IV"u8, .. _comum!]).AsSpan(0, 16));

        private void Verificar(byte[] d, Resposta r)
        {
            if (d.Length == 68 && d[0] == 1)
            {
                (_dele, _assinaturaDele) = (d[4..36], d[36..68]);
                var segredo = RandomNumberGenerator.GetBytes(32);
                _minha = Curvas.X25519Publica(segredo);
                _comum = Curvas.X25519(segredo, _dele);
                var assinatura = Curvas.Assinar(_dono._semente, [.. _minha, .. _dele]);
                using var c = CifraDoPareamento();
                c.Aplicar(assinatura);
                r.Corpo = [.. _minha, .. assinatura];
            }
            else if (d.Length == 68 && d[0] == 0 && _comum != null)
            {
                var assinatura = d[4..];
                using var c = CifraDoPareamento();
                c.Aplicar(new byte[64]); // a nossa assinatura já gastou os primeiros 64 bytes da sequência
                c.Aplicar(assinatura);
                if (!Curvas.Conferir(_assinaturaDele!, [.. _dele!, .. _minha!], assinatura)) { r.Falhar(470, "Client Authentication Failure"); r.Fechar = true; }
            }
            else r.Falhar(400, "Bad Request");
        }

        private void FpSetup(byte[] d, Resposta r)
        {
            if (d.Length == 16 && d[4] == 3 && d[14] < 4) r.Corpo = Playfair.Resposta(d[14]);
            else if (d.Length == 164 && d[4] == 3 && d[12] < 4)
            {
                _mensagemFp = d;
                r.Corpo = [0x46, 0x50, 0x4c, 0x59, 3, 1, 4, 0, 0, 0, 0, 0x14, .. d[144..]];
            }
            else r.Falhar(d.Length is 16 or 164 ? 501 : 400, "Not Implemented");
        }

        private void Preparar(Pedido p, Resposta r)
        {
            if (p.Plist is not { } q) { r.Falhar(400, "Bad Request"); return; }
            var saida = new DictionaryNode();
            _dono.Anotar($"{Id}: SETUP pede {string.Join(", ", q.Keys)}; hora: {(q.TryGetValue("timingProtocol", out var th) ? (th as StringNode)?.Value : "-")}");
            if (q.TryGetValue("ekey", out var ek) && ek is DataNode { Value.Length: 72 } ekey)
            {
                if (_mensagemFp == null) { r.Falhar(400, "Bad Request"); return; }
                if (!_dono.Assumir(this)) { r.Falhar(409, "Conflict"); r.Fechar = true; return; }
                _dono.Avisar(this, T("O iPhone se conectou. Esperando a imagem…", "iPhone connected. Waiting for the picture…"));
                _chave = Playfair.Abrir(_mensagemFp, ekey.Value);
                if (_comum != null) _chave = SHA512.HashData([.. _chave, .. _comum])[..16];
                int deles = q.TryGetValue("timingPort", out var tp) && tp is IntegerNode n ? (int)n.Value : 0;
                var udp = Guardar(_dono.AbrirUdp());
                if (deles is > 0 and < 65536)
                    _ = Relogio.RodarAsync(udp, new IPEndPoint(Remoto, deles), _fim.Token);
                saida.Add("timingPort", new IntegerNode(((IPEndPoint)udp.LocalEndPoint!).Port));
                saida.Add("eventPort", new IntegerNode(0));
            }
            if (q.TryGetValue("streams", out var s) && s is ArrayNode pedidos)
            {
                if (_chave == null || pedidos.Count > 4) { r.Falhar(400, "Bad Request"); return; }
                var lista = new ArrayNode();
                foreach (var f in pedidos.OfType<DictionaryNode>())
                {
                    ulong tipo = f.TryGetValue("type", out var t) && t is IntegerNode ti ? ti.Value : 0;
                    _dono.Anotar($"{Id}: fluxo {tipo}");
                    var d = new DictionaryNode { { "type", new IntegerNode(tipo) } };
                    if (tipo == 110 && f.TryGetValue("streamConnectionID", out var id) && id is IntegerNode num)
                    {
                        _video?.Stop();
                        _video = Escutar(_dono.SoLocal);
                        _ = ReceberVideoAsync(_video, num.Value);
                        d.Add("dataPort", new IntegerNode(((IPEndPoint)_video.LocalEndpoint).Port));
                    }
                    else if (tipo == 96)
                    {
                        // O iPhone exige um lugar para mandar o som. Ele chega aqui e é jogado fora.
                        d.Add("dataPort", new IntegerNode(((IPEndPoint)Guardar(_dono.AbrirUdp()).LocalEndPoint!).Port));
                        d.Add("controlPort", new IntegerNode(((IPEndPoint)Guardar(_dono.AbrirUdp()).LocalEndPoint!).Port));
                    }
                    else continue;
                    lista.Add(d);
                }
                saida.Add("streams", lista);
            }
            r.Plist(saida);
        }

        private Socket Guardar(Socket s) { lock (_abertos) _abertos.Add(s); return s; }

        private void Encerrar(Pedido p, Resposta r)
        {
            var tipos = p.Plist is { } q && q.TryGetValue("streams", out var s) && s is ArrayNode a
                ? a.OfType<DictionaryNode>().Select(d => d.TryGetValue("type", out var t) && t is IntegerNode n ? n.Value : 0).ToList() : [];
            r.Campos.Add(("Connection", "close"));
            if (tipos.Contains(96) && !tipos.Contains(110)) return; // só o som parou
            _video?.Stop();
            _video = null;
            if (tipos.Count == 0) r.Fechar = true;
            _dono.Avisar(this, null);
        }

        private async Task ReceberVideoAsync(TcpListener porta, ulong idFluxo)
        {
            try
            {
                using var c = await porta.AcceptTcpClientAsync(_fim.Token);
                _dono.Anotar($"{Id}: vídeo ligado de {c.Client.RemoteEndPoint}");
                bool primeiro = true;
                if (!((IPEndPoint)c.Client.RemoteEndPoint!).Address.Equals(Remoto)) return;
                using var parar = _fim.Token.Register(c.Close);
                var s = new BufferedStream(c.GetStream(), 1 << 17);
                using var cifra = new AesCtr(SHA512.HashData([.. Encoding.ASCII.GetBytes("AirPlayStreamKey" + idFluxo), .. _chave!]).AsSpan(0, 16),
                    SHA512.HashData([.. Encoding.ASCII.GetBytes("AirPlayStreamIV" + idFluxo), .. _chave!]).AsSpan(0, 16));
                var cab = new byte[128];
                byte[] parametros = [];
                while (true)
                {
                    await s.ReadExactlyAsync(cab, _fim.Token);
                    int n = BinaryPrimitives.ReadInt32LittleEndian(cab);
                    if (n is < 0 or > MaxQuadro) throw new InvalidDataException("Quadro de tamanho absurdo.");
                    var d = new byte[n];
                    await s.ReadExactlyAsync(d, _fim.Token);
                    if (cab[4] == 1)
                    {
                        _dono.Anotar($"{Id}: configuração do vídeo, {n} bytes, opção {cab[6]:x2}{cab[7]:x2}, {BinaryPrimitives.ReadSingleLittleEndian(cab.AsSpan(56))}x{BinaryPrimitives.ReadSingleLittleEndian(cab.AsSpan(60))}");
                        if (n > 0) parametros = LerParametros(d);
                        if (cab[6] is 0x56 or 0x5e) _dono.Avisar(this, "O iPhone pausou a imagem. Deixe a tela dele ligada e desbloqueada.");
                    }
                    else if (cab[4] == 0 && n > 0)
                    {
                        cifra.Aplicar(d);
                        bool chave = TrocarTamanhos(d);
                        if (primeiro) _dono.Anotar($"{Id}: primeiro quadro, {n} bytes");
                        primeiro = false;
                        _dono.Entregar(this, new([.. parametros, .. d, 0, 0, 0, 1, 9, 0xF0], chave));
                        parametros = [];
                    }
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidDataException)
            {
                _dono.Anotar($"{Id}: vídeo parou: {e.GetType().Name}: {e.Message}");
                // Vídeo estragado não se recupera: a sequência da cifra se perdeu. Fecha tudo para o iPhone recomeçar.
                if (e is InvalidDataException) Dispose();
                else _dono.Avisar(this, T("A imagem parou de chegar. Se não voltar, escolha o PC de novo no Espelhamento de Tela do iPhone.", "The picture stopped coming in. If it does not return, choose this PC again in Screen Mirroring on the iPhone."));
            }
            finally { porta.Stop(); }
        }

        /// <summary>SPS e PPS do bloco avcC, no formato que o decodificador lê.</summary>
        private static byte[] LerParametros(byte[] d)
        {
            if (d.Length < 11 || d.AsSpan(4, 4).SequenceEqual("hvc1"u8)) throw new InvalidDataException("Formato de vídeo inesperado.");
            int sps = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(6));
            if (sps + 11 > d.Length) throw new InvalidDataException("Configuração do vídeo incompleta.");
            int pps = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(sps + 9));
            if (sps + 11 + pps > d.Length) throw new InvalidDataException("Configuração do vídeo incompleta.");
            return [0, 0, 0, 1, .. d.AsSpan(8, sps), 0, 0, 0, 1, .. d.AsSpan(sps + 11, pps)];
        }

        /// <summary>Troca o tamanho antes de cada parte pela marca 00 00 00 01. Diz se há quadro completo (IDR).</summary>
        private static bool TrocarTamanhos(byte[] d)
        {
            bool chave = false;
            for (int i = 0; i < d.Length;)
            {
                uint n = d.Length - i > 4 ? BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(i)) : 0;
                if (n == 0 || n > d.Length - i - 4 || (d[i + 4] & 0x80) != 0) throw new InvalidDataException("O vídeo não abriu com a chave recebida.");
                BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(i), 1);
                chave |= (d[i + 4] & 0x1f) == 5;
                i += 4 + (int)n;
            }
            return chave;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _fechada, 1) != 0) return;
            _fim.Cancel();
            _video?.Stop();
            lock (_abertos) foreach (var a in _abertos) a.Dispose();
            _tcp.Dispose();
        }
    }
}

/// <summary>
/// Conversa de relógio que o iPhone espera do receptor. As respostas não servem para medir o atraso: no iPhone real a hora
/// de cada quadro vem adiantada em relação a este relógio (a conta deu -74 ms), então não é a hora em que a imagem foi feita.
/// </summary>
internal static class Relogio
{
    private const double De1900 = 2208988800;

    public static async Task RodarAsync(Socket udp, IPEndPoint iphone, CancellationToken ct)
    {
        try
        {
            if (udp.AddressFamily == AddressFamily.InterNetworkV6) iphone = new(iphone.Address.MapToIPv6(), iphone.Port);
            var pedido = new byte[32];
            (pedido[0], pedido[1], pedido[3]) = (0x80, 0xd2, 7);
            var resposta = new byte[128];
            while (true)
            {
                double agora = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                BinaryPrimitives.WriteUInt64BigEndian(pedido.AsSpan(24), (ulong)((agora + De1900) * 4294967296.0));
                await udp.SendToAsync(pedido, iphone, ct);
                using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limite.CancelAfter(500);
                try { if (await udp.ReceiveAsync(resposta, limite.Token) >= 32) resposta.AsSpan(24, 8).CopyTo(pedido.AsSpan(8)); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                await Task.Delay(3000, ct);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }
}
