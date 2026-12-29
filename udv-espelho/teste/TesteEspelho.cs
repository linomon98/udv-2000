// Teste do espelhamento contra testes/iphone_simulado.py. Uso: Teste espelho-simulado <porta> <último quadro.bgra> [segundos]
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Nucleo.Espelho;

internal static class TesteEspelho
{
    [SupportedOSPlatform("windows")]
    public static async Task<int> RodarAsync(string[] a)
    {
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync("127.0.0.1", int.Parse(a[1]));
        var t = Stopwatch.StartNew();
        SessaoEspelho s;
        try { s = await SessaoEspelho.AbrirAsync(tcp.GetStream()); }
        catch (ErroEspelho e) { Console.WriteLine($"ERRO ESPERADO? {e.Message}"); return 3; }
        Console.WriteLine($"Aberto em {t.ElapsedMilliseconds} ms");
        double limite = a.Length > 3 ? double.Parse(a[3]) : 60;
        int quadros = 0, imagens = 0;
        long msDecodificar = 0, pior = 0;
        var img = new Imagem();
        var fio = new Thread(() =>
        {
            using var d = new Decodificador();
            try
            {
                using var ocioso = new CancellationTokenSource();
                while (t.Elapsed.TotalSeconds < limite)
                {
                    using var espera = new CancellationTokenSource(1500);
                    var q = s.Quadros.ReadAsync(espera.Token).AsTask().GetAwaiter().GetResult();
                    quadros++;
                    var i = Stopwatch.StartNew();
                    if (d.Decodificar(q.Dados, img)) imagens++;
                    msDecodificar += i.ElapsedMilliseconds;
                    if (quadros > 5) pior = Math.Max(pior, i.ElapsedMilliseconds);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Console.WriteLine($"Fim: {(e.InnerException ?? e).Message}"); }
        });
        fio.SetApartmentState(ApartmentState.MTA);
        fio.Start();
        fio.Join();
        Console.WriteLine($"{quadros} quadros, {imagens} imagens {img.Largura}x{img.Altura}, {s.PacotesRecebidos} pacotes, {s.QuadrosDescartados} descartados, média {1.0 * msDecodificar / Math.Max(1, quadros):0.0} ms, pior {pior} ms, conversão {Decodificador.MsConverter / Math.Max(1, imagens):0.0} ms");
        File.WriteAllBytes(a[2], img.Bgra);
        await s.DisposeAsync();
        return 0;
    }
}
