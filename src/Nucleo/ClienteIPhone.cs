using static Nucleo.Idioma;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Netimobiledevice;
using Netimobiledevice.Lockdown;
using Netimobiledevice.Plist;
using Netimobiledevice.Usbmuxd;

namespace Nucleo;

/// <summary>
/// Acesso SOMENTE LEITURA às mídias do iPhone. Nenhum método daqui grava, renomeia
/// ou apaga arquivos no aparelho; veja <see cref="LeitorAfc"/>.
/// </summary>
public sealed class ClienteIPhone : IDisposable
{
    private static readonly HashSet<string> ExtVideo = new(StringComparer.OrdinalIgnoreCase) { ".mov", ".mp4", ".m4v", ".braw", ".mxf" };
    private static readonly HashSet<string> ExtFoto = new(StringComparer.OrdinalIgnoreCase) { ".heic", ".heif", ".jpg", ".jpeg", ".png", ".dng", ".gif", ".webp", ".avif", ".tif", ".tiff", ".bmp" };

    private readonly UsbmuxLockdownClient _lockdown;
    private readonly LeitorAfc _afc;    // lista, catálogo e cópias
    private readonly LeitorAfc _minis;  // conexão à parte: miniaturas não esperam uma cópia longa

    private Dictionary<string, Video> _proxies = []; // pelo caminho do original, sem extensão
    private readonly LeitorAfc? _bmd;   // pasta do Blackmagic Camera; null se o app não está instalado

    private const string AppBlackmagic = "com.blackmagic-design.DaVinciCamera";

    public bool TemBlackmagic => _bmd != null;
    public string Nome { get; }
    public string Modelo { get; }
    public string VersaoIos { get; }
    public string Serial { get; }

    private ClienteIPhone(UsbmuxLockdownClient lockdown, LeitorAfc afc, LeitorAfc minis, LeitorAfc? bmd, string serial)
    {
        (_lockdown, _afc, _minis, _bmd, Serial) = (lockdown, afc, minis, bmd, serial);
        Nome = lockdown.DeviceName;
        Modelo = lockdown.ProductFriendlyName;
        VersaoIos = lockdown.OsVersion.ToString();
    }

    public static async Task<string?> PrimeiroNoCaboAsync() =>
        (await Task.Run(() => Usbmux.GetDeviceList())).FirstOrDefault(d => d.ConnectionType == UsbmuxdConnectionType.Usb)?.Serial;

    /// <summary>Conecta e, se necessário, espera a pessoa tocar em "Confiar" no iPhone.</summary>
    public static async Task<ClienteIPhone> ConectarAsync(string serial, Action<string>? avisar = null, CancellationToken ct = default)
    {
        // O registro de pareamento contém chaves privadas: fica na pasta do usuário, nunca na pasta atual.
        var registros = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GerenciadorIPhone", "pareamento");
        Directory.CreateDirectory(registros);
        var lockdown = await Pareamento.AbrirAsync(serial, registros, avisar, ct);
        LeitorAfc? afc = null;
        try
        {
            afc = new LeitorAfc(await Task.Run(() => lockdown.StartLockdownService("com.apple.afc"), ct));
            var minis = new LeitorAfc(await Task.Run(() => lockdown.StartLockdownService("com.apple.afc"), ct));
            return new ClienteIPhone(lockdown, afc, minis, await AbrirDocumentosAsync(lockdown, AppBlackmagic, ct), serial);
        }
        catch
        {
            afc?.Dispose();
            lockdown.Dispose();
            throw;
        }
    }

    /// <summary>Abre a pasta Documentos que um app compartilha pelo cabo, ou null se ele não existe ou não compartilha.</summary>
    private static async Task<LeitorAfc?> AbrirDocumentosAsync(UsbmuxLockdownClient lockdown, string app, CancellationToken ct)
    {
        ServiceConnection? con = null;
        try
        {
            con = await Task.Run(() => lockdown.StartLockdownService("com.apple.mobile.house_arrest"), ct);
            var pedido = new DictionaryNode { { "Command", new StringNode("VendDocuments") }, { "Identifier", new StringNode(app) } };
            var r = await con.SendReceivePlistAsync(pedido, ct);
            if (r?.AsDictionaryNode().ContainsKey("Error") == false) return new LeitorAfc(con);
        }
        catch (Exception e) when (e is not OperationCanceledException) { /* o resto do programa funciona sem este app */ }
        con?.Dispose();
        return null;
    }

    private async Task ListarBlackmagicAsync(List<Video> saida, CancellationToken ct)
    {
        if (_bmd == null) return;
        var achados = new List<Video>();
        var pastas = new Stack<(string Caminho, int Nivel)>([("/Documents", 0)]);
        while (pastas.TryPop(out var p))
        {
            List<string> nomes;
            try { nomes = await _bmd.ListarAsync(p.Caminho, ct); }
            catch (ErroAfc) { continue; }
            var caminhos = nomes.Where(n => !n.StartsWith('.')).Select(n => $"{p.Caminho}/{n}").ToList();
            var infos = await _bmd.InfosAsync(caminhos, ct);
            for (int i = 0; i < caminhos.Count; i++)
            {
                if (infos[i] is not { } info) continue;
                if (info.Pasta) { if (p.Nivel < 6) pastas.Push((caminhos[i], p.Nivel + 1)); }
                else if (ExtVideo.Contains(Path.GetExtension(caminhos[i])))
                    achados.Add(new Video(caminhos[i], info.Tamanho, info.Criado, false)
                    { Origem = Origem.Blackmagic, Proxy = p.Caminho.EndsWith("/Proxy", StringComparison.OrdinalIgnoreCase) });
            }
        }
        _proxies = achados.Where(v => v.Proxy).GroupBy(SemProxy, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var originais = achados.Where(v => !v.Proxy).Select(v => Path.ChangeExtension(v.Caminho, null)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        saida.AddRange(achados.Select(v => v.Proxy
            ? v with { SemOriginal = !originais.Contains(SemProxy(v)) }
            : v));
    }

    /// <summary>Caminho, sem extensão, do original a que um proxy pertence.</summary>
    private static string SemProxy(Video v) => Path.ChangeExtension(v.Caminho.Remove(v.Caminho.LastIndexOf("/Proxy/", StringComparison.OrdinalIgnoreCase), 6), null);

    private LeitorAfc Leitor(Video v, LeitorAfc fotos) => v.Caminho.StartsWith("/Documents/", StringComparison.Ordinal) ? _bmd! : fotos;

    /// <summary>Codec, resolução, fps e duração lidos do cabeçalho do vídeo.</summary>
    public async Task<InfoMov?> InfoVideoAsync(Video v, CancellationToken ct = default)
    {
        try { return await Leitor(v, _minis).TrechosAsync(v.Caminho, ler => LeitorMov.LerAsync(v.Tamanho, ler), ct); }
        catch (Exception e) when (e is ErroAfc or ArgumentException or IndexOutOfRangeException) { return null; }
    }

    /// <summary>Vídeos e fotos do app Fotos e vídeos do Blackmagic Camera, do mais novo para o mais antigo.</summary>
    public async Task<List<Video>> ListarAsync(CancellationToken ct = default)
    {
        var achados = new List<Video>();
        foreach (var pasta in await _afc.ListarAsync("/DCIM", ct))
        {
            if (pasta.StartsWith('.')) continue;
            List<string> nomes;
            try { nomes = await _afc.ListarAsync($"/DCIM/{pasta}", ct); }
            catch (ErroAfc) { continue; } // não é uma pasta

            var fotos = nomes.Where(n => ExtFoto.Contains(Path.GetExtension(n)))
                             .Select(n => Path.GetFileNameWithoutExtension(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var caminhos = nomes.Where(n => ExtVideo.Contains(Path.GetExtension(n)) || ExtFoto.Contains(Path.GetExtension(n))).Select(n => $"/DCIM/{pasta}/{n}").ToList();
            var infos = await _afc.InfosAsync(caminhos, ct);
            for (int i = 0; i < caminhos.Count; i++)
            {
                if (infos[i] is not { Pasta: false } info) continue;
                // Um .MOV com foto de mesmo nome é a parte animada de uma Live Photo.
                var foto = ExtFoto.Contains(Path.GetExtension(caminhos[i]));
                var live = !foto && fotos.Contains(Path.GetFileNameWithoutExtension(caminhos[i]));
                achados.Add(new Video(caminhos[i], info.Tamanho, info.Criado, live) { Foto = foto });
            }
        }
        await ListarBlackmagicAsync(achados, ct);
        return [.. achados.OrderByDescending(v => v.Data)];
    }

    /// <summary>
    /// O Blackmagic Camera não deixa miniaturas prontas: lemos um quadro do clipe e decodificamos no PC.
    /// Se o formato do original não abre no Windows (ProRes), usa o proxy dele.
    /// </summary>
    private async Task<byte[]?> MiniaturaBlackmagicAsync(Video v, CancellationToken ct)
    {
        byte[]? escura = null;
        Video?[] fontes = [v, v.Proxy ? null : _proxies.GetValueOrDefault(Path.ChangeExtension(v.Caminho, null))];
        foreach (var f in fontes)
            foreach (var ponto in f == null ? [] : new[] { .1, .5 }) // o segundo só se o primeiro for preto
                try
                {
                    var q = await _bmd!.TrechosAsync(f!.Caminho, ler => LeitorMov.QuadroAsync(f.Tamanho, ler, ponto), ct);
                    if (q == null) break;
                    var bmp = await Task.Run(() => OperatingSystem.IsWindows() ? MiniaturaMov.Fazer(q) : null, ct);
                    if (bmp != null && !MiniaturaMov.Escura(bmp)) return bmp;
                    escura ??= bmp;
                }
                catch (Exception e) when (e is ErroAfc or ErroVideo or ArgumentException or IndexOutOfRangeException or InvalidDataException or System.Runtime.InteropServices.COMException) { break; }
        return escura;
    }

    /// <summary>Miniatura (JPEG que o próprio iPhone já gerou, ou BMP feito aqui), ou null.</summary>
    public async Task<byte[]?> MiniaturaAsync(Video v, CancellationToken ct = default)
    {
        if (v.Origem == Origem.Blackmagic) return await MiniaturaBlackmagicAsync(v, ct);
        var dir = "/PhotoData/Thumbnails/V2" + v.Caminho;
        try
        {
            var jpg = (await _minis.ListarAsync(dir, ct)).FirstOrDefault(n => n.EndsWith(".JPG", StringComparison.OrdinalIgnoreCase));
            if (jpg == null) return null;
            using var m = new MemoryStream();
            await _minis.LerAsync($"{dir}/{jpg}", async b => await m.WriteAsync(b), ct);
            return m.ToArray();
        }
        catch (ErroAfc) { return null; }
    }

    /// <summary>
    /// Lê uma cópia temporária do catálogo do app Fotos para obter a duração, o que está só no iCloud
    /// e o que o iPhone não mostra (Apagados e Ocultos). A cópia é apagada em seguida.
    /// </summary>
    public async Task<(Dictionary<string, TimeSpan> Duracoes, int SoNoICloud, HashSet<string> ForaDaVista)> LerCatalogoAsync(IEnumerable<Video> locais, CancellationToken ct = default)
    {
        var temp = Directory.CreateTempSubdirectory("gerenciador-iphone-").FullName;
        try
        {
            var db = Path.Combine(temp, "Photos.sqlite");
            await BaixarAsync(_afc, "/PhotoData/Photos.sqlite", db, null, ct);
            try { await BaixarAsync(_afc, "/PhotoData/Photos.sqlite-wal", db + "-wal", null, ct); } catch (ErroAfc) { }

            var presentes = locais.Select(v => v.Caminho).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var duracoes = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
            var fora = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int nuvem = 0;
            using var con = new SqliteConnection($"Data Source={db};Pooling=False");
            await con.OpenAsync(ct);
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT ZDIRECTORY, ZFILENAME, ZDURATION, ZTRASHEDSTATE<>0 OR IFNULL(ZHIDDEN,0)<>0 FROM ZASSET WHERE ZKIND IN (0,1) AND ZDIRECTORY LIKE 'DCIM/%'";
            using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var caminho = $"/{r.GetString(0)}/{r.GetString(1)}";
                if (r.GetInt64(3) != 0) { fora.Add(caminho); continue; }
                if (!r.IsDBNull(2)) duracoes[caminho] = TimeSpan.FromSeconds(r.GetDouble(2));
                if (!presentes.Contains(caminho)) nuvem++;
            }
            // O clipe de uma Live Photo não tem linha própria no catálogo: segue a foto dele.
            var bases = fora.Select(c => Path.ChangeExtension(c, null)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            fora.UnionWith(locais.Where(v => v.LivePhoto && bases.Contains(Path.ChangeExtension(v.Caminho, null))).Select(v => v.Caminho));
            return (duracoes, nuvem, fora);
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }

    /// <summary>
    /// Copia para o PC em arquivo .parcial, confere tamanho e SHA-256 relendo o disco,
    /// e só então dá o nome final. Nunca sobrescreve um arquivo existente.
    /// </summary>
    public async Task<Copia> CopiarAsync(Video v, string pasta, IProgress<long>? progresso = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(pasta);
        var destino = Path.Combine(pasta, v.Nome);
        for (int n = 2; File.Exists(destino); n++)
        {
            var f = new FileInfo(destino);
            if (f.Length == v.Tamanho && Math.Abs((f.LastWriteTime - v.Data).TotalSeconds) < 3)
                return new(ResultadoCopia.JaExistia, destino, "");
            destino = Path.Combine(pasta, $"{Path.GetFileNameWithoutExtension(v.Nome)} ({n}){Path.GetExtension(v.Nome)}");
        }

        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(pasta))!).AvailableFreeSpace < v.Tamanho + 200L * 1024 * 1024)
            throw new IOException(T("Não há espaço livre suficiente no disco de destino.", "There is not enough free space on the destination drive."));

        var parcial = destino + ".parcial";
        try
        {
            var origem = await BaixarAsync(Leitor(v, _afc), v.Caminho, parcial, progresso, ct);
            if (new FileInfo(parcial).Length != v.Tamanho) throw new IOException(T($"Cópia incompleta de {v.Nome}.", $"{v.Nome} was not copied completely."));
            string gravado;
            await using (var f = File.OpenRead(parcial)) gravado = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
            if (gravado != origem) throw new IOException(T($"A verificação de {v.Nome} falhou.", $"{v.Nome} did not pass verification."));
            File.SetLastWriteTime(parcial, v.Data);
            File.Move(parcial, destino);
            return new(ResultadoCopia.Copiado, destino, gravado);
        }
        catch { File.Delete(parcial); throw; }
    }

    private static async Task<string> BaixarAsync(LeitorAfc afc, string caminho, string destino, IProgress<long>? progresso, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var saida = new FileStream(destino, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true);
        long lido = 0;
        await afc.LerAsync(caminho, async b =>
        {
            hash.AppendData(b);
            await saida.WriteAsync(b, ct);
            progresso?.Report(lido += b.Length);
        }, ct);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public void Dispose()
    {
        _afc.Dispose();
        _minis.Dispose();
        _bmd?.Dispose();
        _lockdown.Dispose();
    }
}
