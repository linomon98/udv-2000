using static Nucleo.Idioma;
using System.Buffers.Binary;
using System.Text;

namespace Nucleo;

/// <param name="Fps">Ritmo escolhido na gravação: o do intervalo mais comum entre os quadros.</param>
/// <param name="Media">Quadros gravados por segundo; foge do ritmo quando o iPhone perde ou repete quadros.</param>
public sealed record InfoMov(TimeSpan Duracao, string Codec, int Largura, int Altura, double Fps, double Media)
{
    public string Resumo => $"{Codec}, {Largura}×{Altura}, {Math.Round(Fps, 2):0.##} fps{(Math.Abs(Media - Fps) > .5 ? T($" (média {Media:0.0})", $" (average {Media:0.0})") : "")}";
    public int Linhas => Math.Min(Largura, Altura);
    /// <summary>Resolução e fps, como no filtro: "4K · 60 fps".</summary>
    public string Tamanho => $"{Linhas switch { 2160 => "4K", 4320 => "8K", var n => $"{n}p" }} · {Math.Round(Fps):0} fps";
    public string Curto => $"{Codec} · {Tamanho}";
}

/// <summary>Lê codec, resolução, fps e duração do cabeçalho (moov) de um MOV/MP4, sem baixar o vídeo.</summary>
public static class LeitorMov
{
    public delegate Task<byte[]> LerTrecho(long inicio, int tamanho);

    public static async Task<InfoMov?> LerAsync(long tamanho, LerTrecho ler) => await MoovAsync(tamanho, ler) is { } m ? Interpretar(m) : null;

    /// <summary>Lê um quadro-chave perto do ponto pedido (0 a 1 da duração). Null se não for H.265 nem H.264.</summary>
    public static async Task<QuadroMov?> QuadroAsync(long tamanho, LerTrecho ler, double ponto)
    {
        if (await MoovAsync(tamanho, ler) is not { } moov) return null;
        foreach (var (tipo, trak) in Atomos(moov))
        {
            if (tipo != "trak" || Local(trak, ponto) is not { } q) continue;
            if (q.Tamanho is <= 0 or > 32 * 1024 * 1024 || q.Inicio + q.Tamanho > tamanho) return null;
            return new(AnexoB(q.Cabecalho, await ler(q.Inicio, q.Tamanho), q.Prefixo), q.H264, q.Giro);
        }
        return null;
    }

    private static uint U32(ReadOnlySpan<byte> d, long p) => BinaryPrimitives.ReadUInt32BigEndian(d[(int)p..]);

    private static (long Inicio, int Tamanho, byte[] Cabecalho, int Prefixo, bool H264, int Giro)? Local(ReadOnlyMemory<byte> trak, double ponto)
    {
        var mdia = Achar(trak, "mdia");
        var hdlr = Achar(mdia, "hdlr").Span;
        if (hdlr.Length < 12 || Encoding.Latin1.GetString(hdlr.Slice(8, 4)) != "vide") return null;
        var stbl = Achar(mdia, "minf", "stbl");
        var stsd = Achar(stbl, "stsd");
        if (stsd.Length < 94) return null;
        var codec = Encoding.Latin1.GetString(stsd.Span.Slice(12, 4));
        bool h264 = codec is "avc1" or "avc3";
        if (!h264 && codec is not ("hvc1" or "hev1")) return null;
        var conf = Achar(stsd[94..(int)Math.Min(stsd.Length, 8 + U32(stsd.Span, 8))], h264 ? "avcC" : "hvcC").Span;
        ReadOnlySpan<byte> stss = Achar(stbl, "stss").Span, stsz = Achar(stbl, "stsz").Span, stsc = Achar(stbl, "stsc").Span, stco = Achar(stbl, "stco").Span, co64 = Achar(stbl, "co64").Span;
        if (conf.Length < 7 || stsz.Length < 12 || stsc.Length < 20 || (stco.Length < 12 && co64.Length < 16)) return null;

        int total = (int)U32(stsz, 8), alvo = (int)(total * ponto), escolhido = stss.Length < 12 ? alvo : 0;
        for (int p = 8; p + 4 <= stss.Length; p += 4) // stss lista os quadros-chave em ordem, contando de 1
        {
            int k = (int)U32(stss, p) - 1;
            if (k > alvo && p > 8) break;
            escolhido = k;
        }
        if (escolhido < 0 || escolhido >= total) return null;

        uint fixo = U32(stsz, 4);
        int Tam(ReadOnlySpan<byte> z, int i) => fixo != 0 ? (int)fixo : (int)U32(z, 12 + 4L * i);
        int bloco = 1, primeiro = 0; // stsc: a partir de qual bloco, quantos quadros em cada um
        for (int p = 8; ; p += 12)
        {
            int por = (int)U32(stsc, p + 4);
            if (por <= 0) return null;
            int ate = p + 24 <= stsc.Length ? (int)U32(stsc, p + 12) : int.MaxValue;
            long cabem = (long)(ate - bloco) * por;
            if (escolhido - primeiro < cabem) { int n = (escolhido - primeiro) / por; bloco += n; primeiro += n * por; break; }
            (primeiro, bloco) = (primeiro + (int)cabem, ate);
        }
        long inicio = stco.Length >= 12 ? U32(stco, 8 + 4L * (bloco - 1)) : BinaryPrimitives.ReadInt64BigEndian(co64[(8 + 8 * (bloco - 1))..]);
        for (int i = primeiro; i < escolhido; i++) inicio += Tam(stsz, i);

        // A matriz do tkhd diz se o clipe foi gravado em pé.
        var tkhd = Achar(trak, "tkhd").Span;
        int m = tkhd.Length > 0 && tkhd[0] == 1 ? 52 : 40, giro = 0;
        if (tkhd.Length >= m + 36) giro = ((int)U32(tkhd, m), (int)U32(tkhd, m + 4)) switch { (0, > 0) => 90, (< 0, 0) => 180, (0, < 0) => 270, _ => 0 };

        using var cab = new MemoryStream();
        void Por(ReadOnlySpan<byte> d) { cab.Write([0, 0, 0, 1]); cab.Write(d); }
        int Lista(ReadOnlySpan<byte> c, int p, int n)
        {
            for (; n > 0; n--) { int t = BinaryPrimitives.ReadUInt16BigEndian(c[p..]); Por(c.Slice(p + 2, t)); p += 2 + t; }
            return p;
        }
        if (h264) { int p = Lista(conf, 6, conf[5] & 31); Lista(conf, p + 1, conf[p]); }
        else for (int p = 23, n = conf[22]; n > 0; n--) p = Lista(conf, p + 3, BinaryPrimitives.ReadUInt16BigEndian(conf[(p + 1)..]));
        return (inicio, Tam(stsz, escolhido), cab.ToArray(), (conf[h264 ? 4 : 21] & 3) + 1, h264, giro);
    }

    /// <summary>Troca o tamanho antes de cada pedaço pelo marcador que os decodificadores esperam.</summary>
    private static byte[] AnexoB(byte[] cabecalho, byte[] quadro, int prefixo)
    {
        using var s = new MemoryStream(cabecalho.Length + quadro.Length + 64);
        s.Write(cabecalho);
        for (int p = 0; p + prefixo <= quadro.Length;)
        {
            int n = 0;
            for (int i = 0; i < prefixo; i++) n = n << 8 | quadro[p++];
            if (n <= 0 || n > quadro.Length - p) break;
            s.Write([0, 0, 0, 1]);
            s.Write(quadro, p, n);
            p += n;
        }
        return s.ToArray();
    }

    private static async Task<ReadOnlyMemory<byte>?> MoovAsync(long tamanho, LerTrecho ler)
    {
        long pos = 0;
        for (int i = 0; i < 64 && pos + 16 <= tamanho; i++)
        {
            var c = await ler(pos, 16);
            long n = BinaryPrimitives.ReadUInt32BigEndian(c);
            var tipo = Encoding.Latin1.GetString(c, 4, 4);
            int cab = 8;
            if (n == 1) { n = BinaryPrimitives.ReadInt64BigEndian(c.AsSpan(8)); cab = 16; }
            else if (n == 0) n = tamanho - pos;
            if (n < cab) return null;
            if (tipo == "moov") return n > 32 * 1024 * 1024 ? null : await ler(pos + cab, (int)n - cab);
            pos += n;
        }
        return null;
    }

    private static IEnumerable<(string Tipo, ReadOnlyMemory<byte> Dados)> Atomos(ReadOnlyMemory<byte> m)
    {
        while (m.Length >= 8)
        {
            long n = BinaryPrimitives.ReadUInt32BigEndian(m.Span);
            if (n < 8 || n > m.Length) yield break;
            yield return (Encoding.Latin1.GetString(m.Span.Slice(4, 4)), m[8..(int)n]);
            m = m[(int)n..];
        }
    }

    private static ReadOnlyMemory<byte> Achar(ReadOnlyMemory<byte> m, params string[] caminho)
    {
        foreach (var t in caminho) m = Atomos(m).FirstOrDefault(a => a.Tipo == t).Dados;
        return m;
    }

    private static (uint Escala, ulong Duracao) Tempo(ReadOnlySpan<byte> d) => d.Length < 20 ? (0, 0) : d[0] == 1
        ? (BinaryPrimitives.ReadUInt32BigEndian(d[20..]), BinaryPrimitives.ReadUInt64BigEndian(d[24..]))
        : (BinaryPrimitives.ReadUInt32BigEndian(d[12..]), BinaryPrimitives.ReadUInt32BigEndian(d[16..]));

    private static InfoMov? Interpretar(ReadOnlyMemory<byte> moov)
    {
        foreach (var (tipo, trak) in Atomos(moov))
        {
            if (tipo != "trak") continue;
            var mdia = Achar(trak, "mdia");
            var hdlr = Achar(mdia, "hdlr").Span;
            if (hdlr.Length < 12 || Encoding.Latin1.GetString(hdlr.Slice(8, 4)) != "vide") continue;
            var stbl = Achar(mdia, "minf", "stbl");
            var stsd = Achar(stbl, "stsd").Span;
            var stts = Achar(stbl, "stts").Span;
            var (escala, duracao) = Tempo(Achar(mdia, "mdhd").Span);
            if (stsd.Length < 44 || stts.Length < 8 || escala == 0 || duracao == 0) continue;
            ulong quadros = 0;
            var intervalos = new Dictionary<uint, ulong>();
            for (int p = 8; p + 8 <= stts.Length; p += 8)
            {
                var (n, passo) = (BinaryPrimitives.ReadUInt32BigEndian(stts[p..]), BinaryPrimitives.ReadUInt32BigEndian(stts[(p + 4)..]));
                quadros += n;
                if (passo > 0) intervalos[passo] = intervalos.GetValueOrDefault(passo) + n;
            }
            if (intervalos.Count == 0) continue;
            var seg = (double)duracao / escala;
            var codec = Encoding.Latin1.GetString(stsd.Slice(12, 4));
            return new(TimeSpan.FromSeconds(seg), codec switch
            {
                "hvc1" or "hev1" => "H.265", "avc1" => "H.264",
                "apch" => "ProRes 422 HQ", "apcn" => "ProRes 422", "apcs" => "ProRes 422 LT", "apco" => "ProRes 422 Proxy",
                "ap4h" => "ProRes 4444", "ap4x" => "ProRes 4444 XQ", "aprn" => "ProRes RAW", "aprh" => "ProRes RAW HQ", _ => codec.Trim()
            }, BinaryPrimitives.ReadUInt16BigEndian(stsd[40..]), BinaryPrimitives.ReadUInt16BigEndian(stsd[42..]), (double)escala / intervalos.MaxBy(i => i.Value).Key, quadros / seg);
        }
        return null;
    }
}
