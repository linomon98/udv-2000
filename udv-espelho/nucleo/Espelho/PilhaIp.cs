using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Net;
using System.Threading.Channels;

namespace Nucleo.Espelho;

/// <summary>
/// Rede IPv6 mínima dentro do próprio programa: fala TCP (só como cliente) e UDP com o iPhone usando
/// os pacotes que chegam pelo cabo. É o que dispensa instalar um driver de rede no Windows.
/// </summary>
internal sealed class PilhaIp : IDisposable
{
    private const int CabecalhoIp = 40;
    private readonly byte[] _local, _remoto;
    private readonly object _trava = new();
    private readonly Dictionary<ushort, ConexaoTcp> _tcp = [];
    private readonly Dictionary<ushort, PortaUdp> _udp = [];
    private readonly Channel<byte[]> _saida = Channel.CreateUnbounded<byte[]>(new() { SingleReader = true });
    private readonly CancellationTokenSource _fim = new();
    private ushort _proximaPorta = (ushort)Random.Shared.Next(49152, 60000);
    private long _ultimoEnvio, _ultimaChegada;
    private bool _cutucou = true;

    public PilhaIp(IPAddress local, IPAddress remoto, int mtu)
    {
        (_local, _remoto, Mtu) = (local.GetAddressBytes(), remoto.GetAddressBytes(), mtu);
        _ = RelogioAsync();
    }

    public int Mtu { get; }
    public ChannelReader<byte[]> Saida => _saida.Reader;
    public Exception? Falha { get; private set; }

    public async Task<ConexaoTcp> ConectarAsync(int porta, CancellationToken ct)
    {
        ConexaoTcp c;
        lock (_trava)
        {
            VerificarViva();
            c = new ConexaoTcp(this, PortaLivre(), (ushort)porta);
            _tcp[c.PortaLocal] = c;
            c.Iniciar();
        }
        try { await c.Conectada.WaitAsync(TimeSpan.FromSeconds(10), ct); return c; }
        catch { c.Dispose(); throw; }
    }

    public PortaUdp AbrirUdp()
    {
        lock (_trava)
        {
            VerificarViva();
            var u = new PortaUdp(this, PortaLivre());
            return _udp[u.Porta] = u;
        }
    }

    private void VerificarViva()
    {
        if (Falha != null) throw new IOException("A ligação com o iPhone caiu.", Falha);
    }

    private ushort PortaLivre()
    {
        do _proximaPorta = _proximaPorta >= 65000 ? (ushort)49152 : (ushort)(_proximaPorta + 1);
        while (_tcp.ContainsKey(_proximaPorta) || _udp.ContainsKey(_proximaPorta));
        return _proximaPorta;
    }

    internal object Trava => _trava;
    internal void Esquecer(ConexaoTcp c) { lock (_trava) _tcp.Remove(c.PortaLocal); }
    internal void Esquecer(PortaUdp u) { lock (_trava) _udp.Remove(u.Porta); }

    /// <summary>Monta o pacote IPv6 em volta de um segmento e calcula a soma de verificação.</summary>
    internal void Enviar(byte protocolo, int tamanho, int posSoma, SpanAction preencher, bool cutucao = false)
    {
        var p = new byte[CabecalhoIp + tamanho];
        p[0] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(4), (ushort)tamanho);
        p[6] = protocolo;
        p[7] = 64;
        _local.CopyTo(p, 8);
        _remoto.CopyTo(p, 24);
        var corpo = p.AsSpan(CabecalhoIp);
        preencher(corpo);
        var soma = Soma(p.AsSpan(8, 32), corpo, protocolo);
        BinaryPrimitives.WriteUInt16BigEndian(corpo[posSoma..], soma == 0 && protocolo == 17 ? (ushort)0xFFFF : soma);
        if (!cutucao) { Volatile.Write(ref _ultimoEnvio, Environment.TickCount64); _cutucou = false; }
        _saida.Writer.TryWrite(p);
    }

    internal delegate void SpanAction(Span<byte> s);

    internal static ushort Soma(ReadOnlySpan<byte> enderecos, ReadOnlySpan<byte> corpo, byte protocolo)
    {
        ulong s = protocolo + (uint)corpo.Length;
        s += Somar(enderecos) + Somar(corpo);
        while (s >> 16 != 0) s = (s & 0xFFFF) + (s >> 16);
        return (ushort)~s;

        static ulong Somar(ReadOnlySpan<byte> d)
        {
            ulong t = 0;
            for (; d.Length >= 2; d = d[2..]) t += BinaryPrimitives.ReadUInt16BigEndian(d);
            return d.Length == 1 ? t + (uint)(d[0] << 8) : t;
        }
    }

    /// <summary>Entrega um pacote IPv6 completo que chegou do iPhone.</summary>
    public void Receber(ReadOnlySpan<byte> p)
    {
        Volatile.Write(ref _ultimaChegada, Environment.TickCount64);
        if (p.Length < CabecalhoIp || p[0] >> 4 != 6 || !p.Slice(24, 16).SequenceEqual(_local)) return;
        var corpo = p[CabecalhoIp..];
        switch (p[6])
        {
            case 6 when corpo.Length >= 20:
                lock (_trava)
                {
                    if (_tcp.TryGetValue(BinaryPrimitives.ReadUInt16BigEndian(corpo[2..]), out var c)
                        && c.PortaRemota == BinaryPrimitives.ReadUInt16BigEndian(corpo)) c.Receber(corpo);
                }
                break;
            case 17 when corpo.Length >= 8:
                PortaUdp? u;
                lock (_trava) _udp.TryGetValue(BinaryPrimitives.ReadUInt16BigEndian(corpo[2..]), out u);
                int n = BinaryPrimitives.ReadUInt16BigEndian(corpo[4..]);
                if (n >= 8 && n <= corpo.Length) u?.Entregar(corpo[8..n].ToArray());
                break;
            case 58 when corpo.Length >= 8 && corpo[0] == 128: // pedido de eco: responde igual
                var eco = corpo.ToArray();
                Enviar(58, eco.Length, 2, s => { eco.CopyTo(s); s[0] = 129; s[2] = s[3] = 0; });
                break;
        }
    }

    private async Task RelogioAsync()
    {
        using var t = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        try
        {
            while (await t.WaitForNextTickAsync(_fim.Token))
            {
                var agora = Environment.TickCount64;
                lock (_trava) foreach (var c in _tcp.Values.ToArray()) c.Relogio(agora);
                // O iPhone às vezes segura pacotes já recebidos até chegar mais um. Um eco vazio os solta.
                var envio = Volatile.Read(ref _ultimoEnvio);
                if (!_cutucou && Volatile.Read(ref _ultimaChegada) < envio && agora - envio >= 20)
                {
                    _cutucou = true;
                    Enviar(58, 12, 2, s => { s[0] = 128; s[4] = 0x47; s[5] = 0x49; }, cutucao: true);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Derrubar(Exception motivo)
    {
        ConexaoTcp[] tcp; PortaUdp[] udp;
        lock (_trava)
        {
            if (Falha != null) return;
            Falha = motivo;
            (tcp, udp) = ([.. _tcp.Values], [.. _udp.Values]);
            _tcp.Clear();
            _udp.Clear();
            foreach (var c in tcp) c.Derrubar(motivo);
        }
        foreach (var u in udp) u.Encerrar(motivo);
        _fim.Cancel();
        _saida.Writer.TryComplete();
    }

    public void Dispose() => Derrubar(new ObjectDisposedException(nameof(PilhaIp)));
}

internal sealed class PortaUdp(PilhaIp pilha, ushort porta) : IDisposable
{
    private readonly Channel<byte[]> _chegada = Channel.CreateUnbounded<byte[]>();
    public ushort Porta => porta;

    internal void Entregar(byte[] d) => _chegada.Writer.TryWrite(d);
    internal void Encerrar(Exception? e) => _chegada.Writer.TryComplete(e);
    public ValueTask<byte[]> ReceberAsync(CancellationToken ct) => _chegada.Reader.ReadAsync(ct);

    public void Enviar(int destino, byte[] dados) => pilha.Enviar(17, 8 + dados.Length, 6, s =>
    {
        BinaryPrimitives.WriteUInt16BigEndian(s, porta);
        BinaryPrimitives.WriteUInt16BigEndian(s[2..], (ushort)destino);
        BinaryPrimitives.WriteUInt16BigEndian(s[4..], (ushort)(8 + dados.Length));
        dados.CopyTo(s[8..]);
    });

    public void Dispose() { pilha.Esquecer(this); Encerrar(null); }
}

/// <summary>Conexão TCP aberta por nós. Todo o estado é protegido pela trava da pilha.</summary>
internal sealed class ConexaoTcp : IDisposable
{
    private const int JanelaMax = 4 << 20, Escala = 7;
    // Pacotes acima de 8 KB são descartados pelo iPhone no sentido PC -> iPhone; 1340 passa em qualquer versão.
    private const int MaxSegmento = 1340, MaxEmVoo = 256 << 10;
    private const byte FIN = 1, SYN = 2, RST = 4, PSH = 8, ACK = 16;

    private sealed class Segmento { public uint Seq; public byte[] Dados = []; public byte Marcas; public long Enviado; public int Vezes; public uint Fim => Seq + (uint)Dados.Length + ((Marcas & (SYN | FIN)) != 0 ? 1u : 0u); }

    private readonly PilhaIp _pilha;
    private readonly Pipe _chegada = new(new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, useSynchronizationContext: false));
    private readonly Queue<Segmento> _emVoo = new();
    private readonly TaskCompletionSource _conectada = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _espaco = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _escrita = new(1, 1);
    private uint _una, _prox, _esperado;
    private int _janelaDele, _escalaDele, _mss = MaxSegmento;
    private long _naoLidos;
    private uint _janelaAnunciada;
    private bool _aberta, _acabouChegada, _fechada;
    private Exception? _erro;

    public ushort PortaLocal { get; }
    public ushort PortaRemota { get; }
    public Task Conectada => _conectada.Task;

    internal ConexaoTcp(PilhaIp pilha, ushort local, ushort remota)
    {
        (_pilha, PortaLocal, PortaRemota) = (pilha, local, remota);
        _una = _prox = (uint)Random.Shared.NextInt64(uint.MaxValue);
    }

    internal void Iniciar() => EnviarNovo(SYN, []);

    private void EnviarNovo(byte marcas, byte[] dados)
    {
        var s = new Segmento { Seq = _prox, Dados = dados, Marcas = marcas };
        _prox = s.Fim;
        _emVoo.Enqueue(s);
        Transmitir(s);
    }

    private void Transmitir(Segmento s)
    {
        s.Enviado = Environment.TickCount64;
        s.Vezes++;
        Pacote(s.Seq, s.Marcas, s.Dados);
    }

    private void Pacote(uint seq, byte marcas, byte[] dados)
    {
        bool syn = (marcas & SYN) != 0;
        int cab = syn ? 28 : 20;
        if (!syn) marcas |= ACK;
        _janelaAnunciada = (uint)Math.Max(0, JanelaMax - Interlocked.Read(ref _naoLidos));
        _pilha.Enviar(6, cab + dados.Length, 16, b =>
        {
            BinaryPrimitives.WriteUInt16BigEndian(b, PortaLocal);
            BinaryPrimitives.WriteUInt16BigEndian(b[2..], PortaRemota);
            BinaryPrimitives.WriteUInt32BigEndian(b[4..], seq);
            BinaryPrimitives.WriteUInt32BigEndian(b[8..], syn ? 0 : _esperado);
            b[12] = (byte)(cab / 4 << 4);
            b[13] = marcas;
            BinaryPrimitives.WriteUInt16BigEndian(b[14..], syn ? (ushort)65535 : (ushort)Math.Min(65535, _janelaAnunciada >> Escala));
            if (syn)
            {
                b[20] = 2; b[21] = 4;
                BinaryPrimitives.WriteUInt16BigEndian(b[22..], (ushort)(_pilha.Mtu - 60));
                b[24] = 1; b[25] = 3; b[26] = 3; b[27] = Escala;
            }
            dados.CopyTo(b[cab..]);
        });
    }

    private void Confirmar() => Pacote(_prox, 0, []);

    internal void Receber(ReadOnlySpan<byte> s)
    {
        uint seq = BinaryPrimitives.ReadUInt32BigEndian(s[4..]), ack = BinaryPrimitives.ReadUInt32BigEndian(s[8..]);
        int cab = (s[12] >> 4) * 4;
        byte m = s[13];
        int janela = BinaryPrimitives.ReadUInt16BigEndian(s[14..]);
        if (cab < 20 || cab > s.Length) return;
        if (!_aberta)
        {
            if ((m & ACK) == 0 || ack != _prox) return;
            if ((m & RST) != 0) { Derrubar(new IOException("O iPhone recusou a conexão com o serviço.")); return; }
            if ((m & SYN) == 0) return;
            for (var o = s[20..cab]; o.Length > 0 && o[0] != 0;)
            {
                if (o[0] == 1) { o = o[1..]; continue; }
                if (o.Length < 2 || o[1] < 2 || o[1] > o.Length) break;
                if (o[0] == 2 && o[1] == 4) _mss = Math.Min(_mss, BinaryPrimitives.ReadUInt16BigEndian(o[2..]));
                if (o[0] == 3 && o[1] == 3) _escalaDele = Math.Min(14, (int)o[2]);
                o = o[o[1]..];
            }
            (_una, _janelaDele, _esperado, _aberta) = (ack, janela, seq + 1, true);
            _emVoo.Clear();
            Confirmar();
            _conectada.TrySetResult();
            return;
        }
        if ((m & RST) != 0)
        {
            if (seq == _esperado) Derrubar(new IOException("O iPhone encerrou a conexão."));
            return;
        }
        if ((m & ACK) != 0 && (int)(ack - _una) >= 0 && (int)(_prox - ack) >= 0)
        {
            _una = ack;
            _janelaDele = janela << _escalaDele;
            while (_emVoo.TryPeek(out var v) && (int)(ack - v.Fim) >= 0) _emVoo.Dequeue();
            LiberarEscrita();
        }
        var dados = s[cab..];
        bool fin = (m & FIN) != 0;
        if (dados.Length == 0 && !fin) return;
        int repetido = (int)(_esperado - seq);
        // Fora de ordem ou já recebido: repete a confirmação e o iPhone reenvia o que falta.
        if (repetido < 0 || repetido > dados.Length || (repetido == dados.Length && !fin) || _acabouChegada) { Confirmar(); return; }
        dados = dados[repetido..];
        if (dados.Length > 0)
        {
            _esperado += (uint)dados.Length;
            if (!_fechada)
            {
                Interlocked.Add(ref _naoLidos, dados.Length);
                dados.CopyTo(_chegada.Writer.GetSpan(dados.Length));
                _chegada.Writer.Advance(dados.Length);
                _ = _chegada.Writer.FlushAsync();
            }
        }
        if (fin) { _esperado++; _acabouChegada = true; _chegada.Writer.Complete(); }
        Confirmar();
        if (_fechada && _acabouChegada && _emVoo.Count == 0) _pilha.Esquecer(this);
    }

    internal void Relogio(long agora)
    {
        if (!_emVoo.TryPeek(out var s) || agora - s.Enviado < Math.Min(3000, 250L << Math.Min(4, s.Vezes - 1)))
        {
            if (_fechada && _emVoo.Count == 0 && _acabouChegada) _pilha.Esquecer(this);
            return;
        }
        if (s.Vezes >= 8) Derrubar(new TimeoutException("O iPhone parou de responder."));
        else Transmitir(s);
    }

    private void LiberarEscrita()
    {
        var e = _espaco;
        _espaco = new(TaskCreationOptions.RunContinuationsAsynchronously);
        e.TrySetResult();
    }

    public async Task EscreverAsync(ReadOnlyMemory<byte> d, CancellationToken ct)
    {
        await _escrita.WaitAsync(ct);
        try
        {
            while (d.Length > 0)
            {
                Task esperar;
                lock (_pilha.Trava)
                {
                    if (_erro != null || _fechada) throw new IOException("A conexão com o iPhone foi encerrada.", _erro);
                    esperar = _espaco.Task;
                    long voando = _prox - _una;
                    while (d.Length > 0)
                    {
                        // Janela zero: ainda manda 1 byte, cuja repetição serve de sonda.
                        long cabe = Math.Min(_janelaDele, MaxEmVoo) - voando;
                        if (cabe <= 0 && voando == 0) cabe = 1;
                        if (cabe <= 0) break;
                        int n = (int)Math.Min(Math.Min(d.Length, _mss), cabe);
                        EnviarNovo(PSH, d[..n].ToArray());
                        d = d[n..];
                        voando += n;
                    }
                }
                if (d.Length > 0) await esperar.WaitAsync(ct);
            }
        }
        finally { _escrita.Release(); }
    }

    public async Task<byte[]> LerExatoAsync(int n, CancellationToken ct)
    {
        if (n == 0) return [];
        var r = await _chegada.Reader.ReadAtLeastAsync(n, ct);
        if (r.Buffer.Length < n)
        {
            _chegada.Reader.AdvanceTo(r.Buffer.Start, r.Buffer.End);
            throw new IOException("O iPhone encerrou a conexão.", _erro);
        }
        var saida = new byte[n];
        var parte = r.Buffer.Slice(0, n);
        System.Buffers.BuffersExtensions.CopyTo(parte, saida);
        _chegada.Reader.AdvanceTo(parte.End);
        var resta = Interlocked.Add(ref _naoLidos, -n);
        // Avisa que há espaço de novo quando a janela anunciada estava pequena.
        lock (_pilha.Trava)
            if (_aberta && !_acabouChegada && _erro == null && _janelaAnunciada < JanelaMax / 2 && JanelaMax - resta > _janelaAnunciada + JanelaMax / 4) Confirmar();
        return saida;
    }

    internal void Derrubar(Exception e)
    {
        if (_erro != null) return;
        _erro = e;
        _emVoo.Clear();
        _conectada.TrySetException(e);
        if (!_acabouChegada) { _acabouChegada = true; _chegada.Writer.Complete(e); }
        LiberarEscrita();
        _pilha.Esquecer(this);
    }

    public void Dispose()
    {
        lock (_pilha.Trava)
        {
            if (_fechada) return;
            _fechada = true;
            if (_erro != null) return;
            if (_aberta) EnviarNovo(FIN, []);
            else Derrubar(new ObjectDisposedException(nameof(ConexaoTcp)));
            LiberarEscrita();
        }
    }
}
