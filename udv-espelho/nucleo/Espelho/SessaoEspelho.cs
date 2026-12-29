using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace Nucleo.Espelho;

/// <summary>Motivo claro, em português, para o espelhamento não ter começado ou ter parado.</summary>
public sealed class ErroEspelho(string mensagem, Exception? causa = null) : Exception(mensagem, causa);

/// <summary>
/// Transmissão da tela do iPhone pelo cabo, sem driver: túnel, lista de serviços, pedido de vídeo
/// e recepção. Só assiste; não envia toques nem altera nada no aparelho.
/// </summary>
public sealed class SessaoEspelho : IFonteVideo
{
    private const string Servico = "com.apple.coredevice.displayservice";
    private readonly CancellationTokenSource _fim = new();
    private readonly Channel<QuadroVideo> _quadros = Channel.CreateUnbounded<QuadroVideo>();
    private readonly MontadorHevc _montador = new();
    private readonly Tunel _tunel;
    private ConexaoXpc? _descoberta, _video;
    private PortaUdp? _udp;
    private Task _tarefas = Task.CompletedTask;
    private int _portaRetorno;
    private uint _nosso, _dele;
    private long _ultimoPedido, _ultimaChegada;

    private readonly IDisposable? _dono;

    private SessaoEspelho(Tunel t, IDisposable? dono) => (_tunel, _dono) = (t, dono);

    /// <summary>Quadros na ordem certa. Termina com erro se a ligação cair.</summary>
    public ChannelReader<QuadroVideo> Quadros => _quadros.Reader;
    public bool H264 => false;
    public string? Aviso => null;
    public long PacotesRecebidos => _montador.Recebidos;
    public long QuadrosDescartados => _montador.Descartados;

    /// <param name="canal">Conexão já aberta com o serviço CoreDeviceProxy do iPhone. Passa a ser desta sessão.</param>
    /// <param name="dono">O que mais fechar junto com o canal.</param>
    public static async Task<SessaoEspelho> AbrirAsync(Stream canal, IDisposable? dono = null, CancellationToken ct = default)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(40));
        SessaoEspelho? s = null;
        try
        {
            s = new SessaoEspelho(await Tunel.AbrirAsync(canal, limite.Token), dono);
            await s.IniciarAsync(limite.Token);
            return s;
        }
        catch (Exception e)
        {
            if (s != null) await s.DisposeAsync(); else { canal.Dispose(); dono?.Dispose(); }
            if (e is OperationCanceledException && !ct.IsCancellationRequested) throw new ErroEspelho("O iPhone demorou demais para responder. Deixe a tela desbloqueada e tente de novo.", e);
            if (e is ErroEspelho or OperationCanceledException) throw;
            throw new ErroEspelho($"Não consegui abrir o espelhamento: {e.Message}", e);
        }
    }

    private async Task IniciarAsync(CancellationToken ct)
    {
        _descoberta = await ConexaoXpc.AbrirAsync(_tunel.Pilha, _tunel.PortaServicos, ct);
        await _descoberta.EnviarAsync(new()
        {
            ["MessageType"] = "Handshake",
            ["MessagingProtocolVersion"] = 7UL,
            // Precisa ser sempre o mesmo neste PC, senão o iPhone fecha os serviços abertos.
            ["UUID"] = new Guid(MD5.HashData(Encoding.UTF8.GetBytes("GerenciadorIPhone:" + Environment.MachineName))),
            ["Properties"] = new Dictionary<string, object?> { ["RemoteXPCVersionFlags"] = 0x0100000000000006UL, ["SensitivePropertiesVisible"] = true },
            ["Services"] = new Dictionary<string, object?>(),
        }, false, ct);
        var info = await _descoberta.ReceberAsync(ct);
        var versao = info.Dic("Properties")?.GetValueOrDefault("OSVersion") as string;
        if (!Version.TryParse(versao, out var v) || v.Major < 27)
            throw new ErroEspelho($"O espelhamento pelo cabo precisa do iOS 27 ou mais novo. Este iPhone está com o iOS {versao ?? "desconhecido"}.");
        int porta = (int)info.Dic("Services").Dic(Servico).Num("Port");
        if (porta == 0)
            throw new ErroEspelho("Falta preparar o iPhone: o Modo de Desenvolvedor precisa estar ligado e o componente de tela da Apple, carregado.");

        _udp = _tunel.Pilha.AbrirUdp(); // o iPhone começa a mandar vídeo assim que responde
        _video = await ConexaoXpc.AbrirAsync(_tunel.Pilha, porta, ct);
        var con = (await InvocarAsync("startmediastream", "mediastreamstart", new()
        {
            ["clientSupportedFeatures"] = 140UL,
            ["direction"] = "output",
            ["negotiatorOffer"] = OfertaVideo.Montar(Guid.NewGuid().ToString().ToUpperInvariant(), (uint)Random.Shared.NextInt64(1, uint.MaxValue)),
            ["options"] = new Dictionary<string, object?>
            {
                ["AVCMediaStreamNegotiatorAccessNetworkType"] = new Dictionary<string, object?> { ["int"] = 1L },
                ["AVCMediaStreamNegotiatorTransportProtocolType"] = new Dictionary<string, object?> { ["int"] = 2L },
                ["CoreDeviceVideoDisplayMode"] = new Dictionary<string, object?> { ["string"] = "DisplayByID" },
                ["VideoStreamForDisplayID"] = new Dictionary<string, object?> { ["int"] = 1L },
                ["avcMediaStreamOptionClientSessionID"] = new Dictionary<string, object?> { ["uuid"] = Guid.NewGuid() },
            },
            ["receiverIP"] = _tunel.EnderecoPc,
            ["receiverPort"] = (ulong)_udp.Porta,
            ["senderIP"] = _tunel.EnderecoIPhone,
            ["timeout"] = 20UL,
            ["type"] = "video",
        }, ct)).Dic("connection").Dic("streamConfig");
        // Os nomes são do ponto de vista do iPhone: "Remote" somos nós.
        (_portaRetorno, _nosso, _dele) = ((int)con.Num("SourcePort"), (uint)con.Num("RemoteSSRC"), (uint)con.Num("LocalSSRC"));
        if (_portaRetorno == 0 || _nosso == 0) throw new ErroEspelho("O iPhone aceitou o pedido, mas não disse como transmitir a tela.");
        _ultimaChegada = Environment.TickCount64;
        _tarefas = Task.WhenAll(ReceberAsync(), AvisarAsync());
    }

    private async Task<Dictionary<string, object?>> InvocarAsync(string recurso, string acao, Dictionary<string, object?> entrada, CancellationToken ct)
    {
        var r = await _video!.PedirAsync(new()
        {
            ["CoreDevice.CoreDeviceDDIProtocolVersion"] = 2L,
            ["CoreDevice.coreDeviceVersion"] = new Dictionary<string, object?>
            {
                ["components"] = new List<object?> { 629UL, 3UL }, ["originalComponentsCount"] = 2L, ["stringValue"] = "629.3"
            },
            ["CoreDevice.deviceIdentifier"] = Guid.NewGuid().ToString(),
            ["CoreDevice.input"] = entrada,
            ["CoreDevice.invocationIdentifier"] = Guid.NewGuid().ToString(),
            ["CoreDevice.featureIdentifier"] = "com.apple.coredevice.feature." + recurso,
            ["CoreDevice.action"] = new Dictionary<string, object?>(),
            ["CoreDevice.actionIdentifier"] = "com.apple.coredevice.action." + acao,
        }, ct);
        if (r.Dic("CoreDevice.output") is { } saida) return saida;
        var erro = r.Dic("CoreDevice.error");
        if (erro.Num("code") == 9022)
            throw new ErroEspelho("Um app do iPhone está usando a câmera ou o microfone. A Apple não deixa espelhar enquanto isso: feche o app da câmera e tente de novo.");
        throw new ErroEspelho($"O iPhone recusou o pedido: {erro.Dic("userInfo")?.GetValueOrDefault("NSLocalizedDescription") ?? "sem explicação"} (código {erro.Num("code")}).");
    }

    private async Task ReceberAsync()
    {
        try
        {
            while (true)
            {
                var p = await _udp!.ReceberAsync(_fim.Token);
                Volatile.Write(ref _ultimaChegada, Environment.TickCount64);
                var q = _montador.Receber(p, out bool chave);
                if (chave) PedirChave();
                if (q != null) _quadros.Writer.TryWrite(q);
            }
        }
        catch (OperationCanceledException) { _quadros.Writer.TryComplete(); }
        catch (Exception e) { _quadros.Writer.TryComplete(new ErroEspelho("A ligação com o iPhone caiu.", e.InnerException ?? e)); }
    }

    /// <summary>Pede um quadro completo; no máximo dois pedidos por segundo.</summary>
    public void PedirChave()
    {
        var agora = Environment.TickCount64;
        var antes = Interlocked.Read(ref _ultimoPedido);
        if (agora - antes < 500 || Interlocked.CompareExchange(ref _ultimoPedido, agora, antes) != antes) return;
        _udp?.Enviar(_portaRetorno, Rtcp.PedirChave(_nosso, _dele));
    }

    private async Task AvisarAsync()
    {
        using var t = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await t.WaitForNextTickAsync(_fim.Token))
            {
                if (_montador.Recebidos > 0) _udp!.Enviar(_portaRetorno, Rtcp.Relatorio(_nosso, _dele, _montador.MaiorSequencia));
                // Mesmo com a tela parada o iPhone manda um sinal por segundo.
                if (Environment.TickCount64 - Volatile.Read(ref _ultimaChegada) > 15000)
                {
                    _quadros.Writer.TryComplete(new ErroEspelho("O iPhone parou de mandar a imagem. Se você abriu a câmera ou bloqueou a tela, volte e tente de novo."));
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_fim.IsCancellationRequested) return;
        // Sem este pedido o iPhone continua se achando observado, com câmera e microfone bloqueados.
        if (_portaRetorno != 0 && _tunel.Pilha.Falha == null)
            try
            {
                using var t = new CancellationTokenSource(3000);
                await InvocarAsync("stopmediastream", "mediastreamstop", new() { ["stopAll"] = true }, t.Token);
            }
            catch (Exception) { /* já estamos saindo */ }
        _fim.Cancel();
        await _tarefas;
        _quadros.Writer.TryComplete();
        _udp?.Dispose();
        _video?.Dispose();
        _descoberta?.Dispose();
        await Task.Delay(30); // deixa os últimos avisos saírem pelo cabo
        _tunel.Dispose();
        _dono?.Dispose();
    }
}
