// Teste com o iPhone real. Só lê do aparelho. Uso: Teste <pasta de destino> [tamanho máximo em MB]
using System.Diagnostics;
using Nucleo;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

if (args[0] == "culturas") // idiomas com outro calendário não podem mudar o nome das pastas
{
    foreach (var cult in new[] { "pt-BR", "en-US", "th-TH", "ar-SA", "fa-IR", "tr-TR" })
    {
        System.Globalization.CultureInfo.CurrentCulture = new(cult);
        Console.WriteLine($"{cult}: {(Video.PastaDoMes(new(2026, 12, 28)) == "2026-12" ? "ok" : "ERRADO")}");
    }
    return 0;
}
var pasta = args[0];
var maxMb = args.Length > 1 ? int.Parse(args[1]) : 1500;
var t = Stopwatch.StartNew();
void Log(string s) => Console.WriteLine($"[{t.Elapsed.TotalSeconds,6:0.0}s] {s}");

if (!await SuporteApple.GarantirAsync()) { Log("Serviço da Apple não respondeu"); return 1; }
var serial = await ClienteIPhone.PrimeiroNoCaboAsync();
if (serial == null) { Log("Nenhum iPhone no cabo"); return 2; }
using var c = await ClienteIPhone.ConectarAsync(serial, Log);
Log($"Conectado: {c.Modelo}, iOS {c.VersaoIos}");
var todos = await c.ListarAsync();
foreach (var v in todos.Where(v => v.Origem == Origem.Blackmagic))
    Log($"BMD {(v.Proxy ? "proxy" : "orig ")}{(v.SemOriginal ? "*" : " ")} {v.Tamanho / 1e6,6:0} MB  {(await c.InfoVideoAsync(v))?.Resumo ?? "sem cabeçalho"}");
if (args.Contains("minis"))
{
    Directory.CreateDirectory(pasta);
    int n = 0;
    foreach (var v in todos.Where(v => v.Origem == Origem.Blackmagic))
    {
        var ini0 = t.ElapsedMilliseconds;
        var m = await c.MiniaturaAsync(v);
        Log($"{(v.Proxy ? "proxy" : "orig ")} {v.Tamanho / 1e6:0} MB: {(m == null ? "SEM MINIATURA" : $"{m.Length / 1000} KB")} em {t.ElapsedMilliseconds - ini0} ms");
        if (m != null) File.WriteAllBytes(Path.Combine(pasta, $"{n++:00}.bmp"), m);
    }
    return 0;
}
if (args.Contains("fotos"))
{
    var fotos = todos.Where(v => v.Foto).ToList();
    var (_, _, fora) = await c.LerCatalogoAsync(todos);
    Log($"{fotos.Count} fotos, {fotos.Count(f => fora.Contains(f.Caminho))} fora da vista: {string.Join(", ", fotos.GroupBy(f => Path.GetExtension(f.Nome).ToUpper()).Select(g => $"{g.Key} {g.Count()}"))}");
    foreach (var f in fotos.GroupBy(f => Path.GetExtension(f.Nome).ToUpper()).Select(g => g.First()))
        Log($"{Path.GetExtension(f.Nome)}: miniatura {((await c.MiniaturaAsync(f))?.Length ?? 0) / 1000} KB, cópia {(await c.CopiarAsync(f, Path.Combine(pasta, f.Subpasta))).Resultado}, de novo {(await c.CopiarAsync(f, Path.Combine(pasta, f.Subpasta))).Resultado}");
    return 0;
}
if (args.Contains("bmd"))
{
    var b = todos.Where(v => v.Origem == Origem.Blackmagic && !v.Proxy).MinBy(v => v.Tamanho)!;
    var cb = await c.CopiarAsync(b, Path.Combine(pasta, b.Subpasta));
    Log($"Cópia BMD: {cb.Resultado}");
    Console.WriteLine("ARQUIVO " + cb.Destino);
    return 0;
}
var videos = todos.Where(v => !v.LivePhoto && !v.Foto && v.Origem == Origem.Fotos).ToList();
Log($"{videos.Count} vídeos ({videos.Sum(v => v.Tamanho) / 1e9:0.0} GB) e {todos.Count(v => v.LivePhoto)} Live Photos; maior: {videos.Select(v => v.Tamanho).DefaultIfEmpty().Max() / 1e6:0} MB");
int comMini = 0;
foreach (var v in videos.Take(40)) if (await c.MiniaturaAsync(v) != null) comMini++;
Log($"Miniaturas encontradas: {comMini} de {Math.Min(40, videos.Count)}");
try
{
    var (d, nuvem, fora) = await c.LerCatalogoAsync(todos);
    Log($"Catálogo: {videos.Count(v => d.ContainsKey(v.Caminho))} com duração; {nuvem} só no iCloud; {fora.Count} apagados ou ocultos");
}
catch (Exception e) { Log($"Catálogo falhou: {e.GetType().Name}: {e.Message}"); }

var alvo = videos.Where(v => v.Tamanho <= maxMb * 1_000_000L).MaxBy(v => v.Tamanho);
if (alvo == null) { Log("Sem vídeo para copiar"); return 0; }
using (var cancelar = new CancellationTokenSource(1500))
{
    try { await c.CopiarAsync(alvo, pasta, null, cancelar.Token); Log("Cancelamento: a cópia terminou antes"); }
    catch (OperationCanceledException) { Log($"Cancelamento: ok, sobras: {Directory.GetFiles(pasta).Length}, conexão viva: {(await c.ListarAsync()).Count == todos.Count}"); }
}
var ini = t.Elapsed;
var r = await c.CopiarAsync(alvo, pasta);
var seg = (t.Elapsed - ini).TotalSeconds;
Log($"Cópia: {r.Resultado}, {alvo.Tamanho / 1e6:0} MB em {seg:0.0}s ({alvo.Tamanho / 1e6 / seg:0} MB/s com verificação)");
Log($"Segunda cópia: {(await c.CopiarAsync(alvo, pasta)).Resultado}");
Console.WriteLine("ARQUIVO " + r.Destino);
return 0;
