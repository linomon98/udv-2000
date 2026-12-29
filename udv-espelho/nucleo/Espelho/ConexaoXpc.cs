using System.Buffers.Binary;

namespace Nucleo.Espelho;

/// <summary>Conexão com um serviço do iPhone: mensagens XPC dentro de um HTTP/2 mínimo.</summary>
internal sealed class ConexaoXpc : IDisposable
{
    private const int JanelaInicial = 16 << 20, RepoeEm = 1 << 20, QuadroMax = 16384;
    private const byte DADOS = 0, CABECALHOS = 1, REINICIO = 3, AJUSTES = 4, PING = 6, ADEUS = 7, JANELA = 8;

    private readonly ConexaoTcp _tcp;
    private readonly SemaphoreSlim _uma = new(1, 1);
    private readonly Dictionary<int, List<byte>> _parciais = [];
    private readonly Dictionary<int, int> _aRepor = [];
    private ulong _proximoId;
    private long _janelaConexao = 65535, _janelaCanal = 65535, _janelaBase = 65535;

    private ConexaoXpc(ConexaoTcp tcp) => _tcp = tcp;

    public static async Task<ConexaoXpc> AbrirAsync(PilhaIp pilha, int porta, CancellationToken ct)
    {
        var c = new ConexaoXpc(await pilha.ConectarAsync(porta, ct));
        try { await c.ApertoDeMaoAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), ct); return c; }
        catch { c.Dispose(); throw; }
    }

    // A ordem destes quadros importa: o iPhone derruba a conexão se vierem de outro jeito.
    private async Task ApertoDeMaoAsync(CancellationToken ct)
    {
        await _tcp.EscreverAsync("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8.ToArray(), ct);
        var a = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(a, 3);
        BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(2), 100);
        BinaryPrimitives.WriteUInt16BigEndian(a.AsSpan(6), 4);
        BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(8), JanelaInicial);
        await QuadroAsync(AJUSTES, 0, 0, a, ct);
        await QuadroAsync(JANELA, 0, 0, U32(JanelaInicial - 65535), ct);
        await QuadroAsync(CABECALHOS, 4, 1, [], ct);
        await EnviarAsync([], false, ct);
        await QuadroAsync(CABECALHOS, 4, 3, [], ct);
        await QuadroAsync(DADOS, 0, 1, Xpc.Pacote(0x0201, 0, null), ct);
        await QuadroAsync(DADOS, 0, 3, Xpc.Pacote(Xpc.Sempre | Xpc.Inicio, 0, null), ct);
        while (await QuadroRecebidoAsync(ct) is { } q)
            if (q.Tipo == AJUSTES && (q.Marcas & 1) == 0) break;
    }

    private static byte[] U32(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); return b; }

    private async Task QuadroAsync(byte tipo, byte marcas, int canal, byte[] corpo, CancellationToken ct)
    {
        var q = new byte[9 + corpo.Length];
        q[0] = (byte)(corpo.Length >> 16); q[1] = (byte)(corpo.Length >> 8); q[2] = (byte)corpo.Length;
        q[3] = tipo; q[4] = marcas;
        BinaryPrimitives.WriteInt32BigEndian(q.AsSpan(5), canal);
        corpo.CopyTo(q, 9);
        if (tipo == DADOS) { _janelaConexao -= corpo.Length; if (canal == 1) _janelaCanal -= corpo.Length; }
        await _tcp.EscreverAsync(q, ct);
    }

    private readonly record struct Quadro(byte Tipo, byte Marcas, int Canal, byte[] Corpo);

    /// <summary>Lê um quadro e já cuida dos que só tratam de controle de fluxo.</summary>
    private async Task<Quadro> QuadroRecebidoAsync(CancellationToken ct)
    {
        var h = await _tcp.LerExatoAsync(9, ct);
        var q = new Quadro(h[3], h[4], BinaryPrimitives.ReadInt32BigEndian(h.AsSpan(5)) & int.MaxValue,
            await _tcp.LerExatoAsync(h[0] << 16 | h[1] << 8 | h[2], ct));
        switch (q.Tipo)
        {
            case JANELA:
                int mais = BinaryPrimitives.ReadInt32BigEndian(q.Corpo) & int.MaxValue;
                if (q.Canal == 0) _janelaConexao += mais; else if (q.Canal == 1) _janelaCanal += mais;
                break;
            case AJUSTES when (q.Marcas & 1) == 0:
                for (int i = 0; i + 6 <= q.Corpo.Length; i += 6)
                    if (BinaryPrimitives.ReadUInt16BigEndian(q.Corpo.AsSpan(i)) == 4)
                    {
                        long nova = BinaryPrimitives.ReadUInt32BigEndian(q.Corpo.AsSpan(i + 2));
                        _janelaCanal += nova - _janelaBase;
                        _janelaBase = nova;
                    }
                await QuadroAsync(AJUSTES, 1, 0, [], ct);
                break;
            case PING when (q.Marcas & 1) == 0: await QuadroAsync(PING, 1, 0, q.Corpo, ct); break;
            case ADEUS: throw new IOException("O iPhone encerrou o serviço.");
            case REINICIO: throw new IOException("O iPhone recusou o pedido.");
            case DADOS when q.Corpo.Length > 0:
                int n = _aRepor.GetValueOrDefault(q.Canal) + q.Corpo.Length;
                if (n >= RepoeEm)
                {
                    await QuadroAsync(JANELA, 0, 0, U32(n), ct);
                    await QuadroAsync(JANELA, 0, q.Canal, U32(n), ct);
                    n = 0;
                }
                _aRepor[q.Canal] = n;
                break;
        }
        return q;
    }

    public async Task EnviarAsync(Dictionary<string, object?> msg, bool querResposta, CancellationToken ct)
    {
        var p = Xpc.Pacote(Xpc.Sempre | (msg.Count > 0 ? Xpc.TemDados : 0) | (querResposta ? Xpc.QuerResposta : 0), _proximoId, msg);
        for (int i = 0; i < p.Length;)
        {
            int cabe = (int)Math.Min(Math.Min(_janelaConexao, _janelaCanal), Math.Min(QuadroMax, p.Length - i));
            if (cabe <= 0) { await GuardarAsync(await QuadroRecebidoAsync(ct)); continue; }
            await QuadroAsync(DADOS, 0, 1, p[i..(i + cabe)], ct);
            i += cabe;
        }
        // Quem inicia usa números ímpares; só a mensagem vazia de abertura é 0.
        _proximoId = (_proximoId + 1) | 1;
    }

    private Task GuardarAsync(Quadro q)
    {
        if (q.Tipo != DADOS) return Task.CompletedTask;
        if (!_parciais.TryGetValue(q.Canal, out var l)) _parciais[q.Canal] = l = [];
        l.AddRange(q.Corpo);
        return Task.CompletedTask;
    }

    public async Task<Dictionary<string, object?>> ReceberAsync(CancellationToken ct)
    {
        while (true)
        {
            foreach (var l in _parciais.Values)
                while (l.Count >= Xpc.Cabecalho)
                {
                    var tudo = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(l);
                    long n = Xpc.Tamanho(tudo);
                    if (n > 64 << 20) throw new InvalidDataException("Mensagem grande demais do iPhone.");
                    if (l.Count < n) break;
                    var v = Xpc.Ler(tudo[..(int)n]);
                    l.RemoveRange(0, (int)n);
                    if (v is Dictionary<string, object?> { Count: > 0 } d) return d;
                }
            await GuardarAsync(await QuadroRecebidoAsync(ct));
        }
    }

    public async Task<Dictionary<string, object?>> PedirAsync(Dictionary<string, object?> msg, CancellationToken ct)
    {
        await _uma.WaitAsync(ct);
        try { await EnviarAsync(msg, true, ct); return await ReceberAsync(ct); }
        finally { _uma.Release(); }
    }

    public void Dispose() => _tcp.Dispose();
}
