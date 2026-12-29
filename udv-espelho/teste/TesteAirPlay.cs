// Testes do receptor AirPlay sem iPhone.
//   Teste airplay-contas <vetores.json>       confere a chave do vídeo e as curvas com resultados de outras bibliotecas
//   Teste airplay-anuncio                    faz um nome de teste aparecer na rede por 12 s, sem abrir porta
//   Teste airplay <saida.bgra> [segundos]     abre o receptor só neste PC e espera testes/iphone_airplay_simulado.py
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.Json;
using Nucleo.AirPlay;
using Nucleo.Espelho;

internal static class TesteAirPlay
{
    public static int Contas(string arquivo)
    {
        var j = JsonDocument.Parse(File.ReadAllText(arquivo)).RootElement;
        int ruins = 0, total = 0;
        static byte[] H(JsonElement e, string k) => Convert.FromHexString(e.GetProperty(k).GetString()!);
        void Ver(string nome, bool ok) { total++; if (!ok) { ruins++; Console.WriteLine($"DIFERENTE: {nome}"); } }
        foreach (var v in j.GetProperty("playfair").EnumerateArray())
            Ver("playfair", Playfair.Abrir(H(v, "mensagem"), H(v, "ekey")).AsSpan().SequenceEqual(H(v, "chave")));
        foreach (var v in j.GetProperty("x25519").EnumerateArray())
            Ver("x25519", Curvas.X25519(H(v, "segredo"), H(v, "publica")).AsSpan().SequenceEqual(H(v, "comum")));
        foreach (var v in j.GetProperty("ed25519").EnumerateArray())
        {
            byte[] semente = H(v, "semente"), publica = H(v, "publica"), msg = H(v, "mensagem"), ass = H(v, "assinatura");
            Ver("ed25519 pública", Curvas.Ed25519Publica(semente).AsSpan().SequenceEqual(publica));
            Ver("ed25519 assinar", Curvas.Assinar(semente, msg).AsSpan().SequenceEqual(ass));
            Ver("ed25519 conferir", Curvas.Conferir(publica, msg, ass));
            ass[5] ^= 1;
            Ver("ed25519 recusar", !Curvas.Conferir(publica, msg, ass));
        }
        Console.WriteLine($"{total - ruins} de {total} contas iguais");
        return ruins == 0 ? 0 : 1;
    }

    [SupportedOSPlatform("windows10.0.18362")]
    public static int Anunciar()
    {
        using (var an = new Anuncio(("Teste do Gerenciador._airplay._tcp.local", 7000, [("deviceid", "02:00:00:00:00:01"), ("features", "0x5A7FFEE6,0x0")]),
            ("020000000001@Teste do Gerenciador._raop._tcp.local", 7000, [("cn", "0,1,2,3")])))
        {
            Console.WriteLine("ANUNCIADO");
            void Achar(string quando)
            {
                var h = Zeroconf.ZeroconfResolver.ResolveAsync("_airplay._tcp.local.", TimeSpan.FromSeconds(3)).Result.Where(x => x.DisplayName.StartsWith("Teste do")).ToList();
                Console.WriteLine($"{quando}: {(h.Count == 0 ? "NÃO ACHADO" : string.Join("; ", h.Select(x => x.DisplayName + ", endereços: " + x.IPAddresses.Count)))}");
            }
            Achar("no começo");
            typeof(Anuncio).GetMethod("RedeMudou", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(an, [null, EventArgs.Empty]);
            Thread.Sleep(4000);
            Achar("depois de a rede mudar");
        }
        Console.WriteLine("RETIRADO");
        return 0;
    }

    [SupportedOSPlatform("windows10.0.18362")]
    public static async Task<int> ReceberAsync(string[] a)
    {
        await using var r = new ReceptorAirPlay(soLocal: true, registro: a[1] + ".log");
        Console.WriteLine($"PORTA {r.Porta}");
        double limite = a.Length > 2 ? double.Parse(a[2]) : 30;
        var img = new Imagem();
        int quadros = 0, imagens = 0;
        double soma = 0, pior = 0;
        string? aviso = null;
        var t = Stopwatch.StartNew();
        await Task.Run(() =>
        {
            using var d = new Decodificador(h264: true);
            while (t.Elapsed.TotalSeconds < limite)
            {
                if (r.Aviso != aviso) Console.WriteLine($"[{t.Elapsed.TotalSeconds:0.0}] Aviso: {(aviso = r.Aviso)?.Split('\n')[0] ?? "(imagem)"}");
                if (!r.Quadros.TryRead(out var q)) { r.Quadros.WaitToReadAsync().AsTask().Wait(100); continue; }
                quadros++;
                var i = Stopwatch.StartNew();
                if (d.Decodificar(q.Dados, img)) imagens++;
                soma += i.Elapsed.TotalMilliseconds;
                if (quadros > 5) pior = Math.Max(pior, i.Elapsed.TotalMilliseconds);
            }
        });
        Console.WriteLine($"{quadros} quadros, {imagens} imagens {img.Largura}x{img.Altura}, média {soma / Math.Max(1, quadros):0.0} ms, pior {pior:0} ms");
        File.WriteAllBytes(a[1], img.Bgra);
        return 0;
    }
}
