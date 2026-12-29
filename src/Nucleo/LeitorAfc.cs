using System.Buffers.Binary;
using System.Text;
using Netimobiledevice.Lockdown;

namespace Nucleo;

public sealed class ErroAfc(ulong codigo, string caminho) : IOException(Idioma.T($"O iPhone recusou a leitura de {caminho} (código {codigo}).", $"The iPhone refused to read {caminho} (code {codigo})."))
{
    public ulong Codigo { get; } = codigo;
}

public sealed record InfoArquivo(long Tamanho, DateTime Criado, bool Pasta);

/// <summary>
/// Cliente mínimo do protocolo AFC da Apple. Só implementa operações de LEITURA:
/// os códigos de gravar, renomear e apagar não existem aqui, de propósito.
/// </summary>
public sealed class LeitorAfc(ServiceConnection con) : IDisposable
{
    private const ulong Status = 1, LerPasta = 3, Info = 0x0A, Abrir = 0x0D, Ler = 0x0F, Posicionar = 0x11, Fechar = 0x14;
    private const int Cabecalho = 40, Bloco = 1024 * 1024, EmVoo = 8;
    private static readonly byte[] Magica = Encoding.ASCII.GetBytes("CFA6LPAA");
    private readonly SemaphoreSlim _trava = new(1, 1);
    private ulong _pacote;

    private async Task EnviarAsync(ulong op, byte[] corpo)
    {
        var p = new byte[Cabecalho + corpo.Length];
        Magica.CopyTo(p, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(p.AsSpan(8), (ulong)p.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(p.AsSpan(16), (ulong)p.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(p.AsSpan(24), _pacote++);
        BinaryPrimitives.WriteUInt64LittleEndian(p.AsSpan(32), op);
        corpo.CopyTo(p, Cabecalho);
        await con.SendAsync(p, CancellationToken.None);
    }

    private async Task<byte[]> ReceberAsync(string caminho)
    {
        var c = await ExatoAsync(Cabecalho);
        if (!c.AsSpan(0, 8).SequenceEqual(Magica)) throw new IOException(Idioma.T("Resposta inválida do iPhone.", "The iPhone sent an invalid reply."));
        var total = BinaryPrimitives.ReadUInt64LittleEndian(c.AsSpan(8));
        if (total is < Cabecalho or > 64 * 1024 * 1024) throw new IOException(Idioma.T("Resposta inválida do iPhone.", "The iPhone sent an invalid reply."));
        var dados = await ExatoAsync((int)total - Cabecalho);
        if (BinaryPrimitives.ReadUInt64LittleEndian(c.AsSpan(32)) == Status)
        {
            var codigo = BinaryPrimitives.ReadUInt64LittleEndian(dados);
            if (codigo != 0) throw new ErroAfc(codigo, caminho);
            return [];
        }
        return dados;
    }

    private async Task<byte[]> ExatoAsync(int n)
    {
        if (n == 0) return [];
        var b = await con.ReceiveAsync(n, CancellationToken.None);
        return b.Length == n ? b : throw new IOException(Idioma.T("A conexão com o iPhone caiu. Confira o cabo.", "The connection to the iPhone was lost. Check the cable."));
    }

    // Uma operação começada sempre termina: cancelar no meio desalinharia as respostas.
    private async Task<T> ExclusivoAsync<T>(Func<Task<T>> acao, CancellationToken ct)
    {
        await _trava.WaitAsync(ct);
        try { return await acao(); }
        finally { _trava.Release(); }
    }

    private async Task<byte[]> OperarAsync(ulong op, byte[] corpo, string caminho)
    {
        await EnviarAsync(op, corpo);
        return await ReceberAsync(caminho);
    }

    private static byte[] Texto(string s) => Encoding.UTF8.GetBytes(s + "\0");
    private static string[] Partes(byte[] b) => Encoding.UTF8.GetString(b).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    public Task<List<string>> ListarAsync(string pasta, CancellationToken ct = default) => ExclusivoAsync(async () =>
        Partes(await OperarAsync(LerPasta, Texto(pasta), pasta)).Where(n => n is not ("." or "..")).ToList(), ct);

    public Task<InfoArquivo> InfoAsync(string caminho, CancellationToken ct = default) => ExclusivoAsync(async () =>
        Interpretar(await OperarAsync(Info, Texto(caminho), caminho)), ct);

    /// <summary>Consulta vários arquivos enviando os pedidos em lotes, bem mais rápido que um a um.</summary>
    public Task<List<InfoArquivo?>> InfosAsync(IReadOnlyList<string> caminhos, CancellationToken ct = default) => ExclusivoAsync(async () =>
    {
        var r = new List<InfoArquivo?>(caminhos.Count);
        foreach (var lote in caminhos.Chunk(64))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var c in lote) await EnviarAsync(Info, Texto(c));
            foreach (var c in lote)
            {
                try { r.Add(Interpretar(await ReceberAsync(c))); }
                catch (ErroAfc) { r.Add(null); }
            }
        }
        return r;
    }, ct);

    private static InfoArquivo Interpretar(byte[] b)
    {
        var p = Partes(b);
        var d = new Dictionary<string, string>();
        for (int i = 0; i + 1 < p.Length; i += 2) d[p[i]] = p[i + 1];
        var criado = DateTime.UnixEpoch.AddTicks(long.Parse(d["st_birthtime"]) / 100).ToLocalTime();
        return new(long.Parse(d["st_size"]), criado, d["st_ifmt"] == "S_IFDIR");
    }

    /// <summary>Abre um arquivo só para ler trechos soltos dele, como o cabeçalho de um vídeo.</summary>
    public Task<T> TrechosAsync<T>(string caminho, Func<LeitorMov.LerTrecho, Task<T>> usar, CancellationToken ct = default) => ExclusivoAsync(async () =>
    {
        var modo = new byte[8]; modo[0] = 1;
        var alca = (await OperarAsync(Abrir, [.. modo, .. Texto(caminho)], caminho))[..8];
        try
        {
            return await usar(async (inicio, tamanho) =>
            {
                await OperarAsync(Posicionar, [.. alca, .. new byte[8], .. BitConverter.GetBytes(inicio)], caminho);
                using var m = new MemoryStream(tamanho);
                while (m.Length < tamanho)
                {
                    var b = await OperarAsync(Ler, [.. alca, .. BitConverter.GetBytes((ulong)Math.Min(Bloco, tamanho - m.Length))], caminho);
                    if (b.Length == 0) throw new IOException(Idioma.T($"O arquivo {caminho} terminou antes do esperado.", $"The file {caminho} ended too early."));
                    m.Write(b);
                }
                return m.ToArray();
            });
        }
        finally { try { await OperarAsync(Fechar, alca, caminho); } catch (IOException) { /* cabo removido */ } }
    }, ct);

    /// <summary>Lê o arquivo inteiro em blocos, mantendo alguns pedidos em andamento para usar bem o cabo.</summary>
    public Task<long> LerAsync(string caminho, Func<byte[], Task> receber, CancellationToken ct = default) => ExclusivoAsync(async () =>
    {
        var tamanho = Interpretar(await OperarAsync(Info, Texto(caminho), caminho)).Tamanho;
        var modo = new byte[8]; modo[0] = 1; // 1 = somente leitura
        var alca = (await OperarAsync(Abrir, [.. modo, .. Texto(caminho)], caminho))[..8];
        long pedido = 0, lido = 0;
        var fila = new Queue<int>();
        try
        {
            while (lido < tamanho)
            {
                ct.ThrowIfCancellationRequested();
                while (fila.Count < EmVoo && pedido < tamanho)
                {
                    var n = (int)Math.Min(Bloco, tamanho - pedido);
                    await EnviarAsync(Ler, [.. alca, .. BitConverter.GetBytes((ulong)n)]);
                    fila.Enqueue(n);
                    pedido += n;
                }
                var esperado = fila.Dequeue();
                var b = await ReceberAsync(caminho);
                if (b.Length != esperado) throw new IOException(Idioma.T($"O arquivo {caminho} mudou durante a leitura.", $"The file {caminho} changed while it was being read."));
                lido += b.Length;
                await receber(b);
            }
        }
        finally
        {
            try
            {
                while (fila.TryDequeue(out _)) { try { await ReceberAsync(caminho); } catch (ErroAfc) { } }
                await OperarAsync(Fechar, alca, caminho);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { /* cabo removido */ }
        }
        return lido;
    }, ct);

    public void Dispose() => con.Dispose();
}
