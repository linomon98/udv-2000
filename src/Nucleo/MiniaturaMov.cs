using System.Buffers.Binary;
using System.Runtime.Versioning;

namespace Nucleo;

/// <summary>Um quadro completo tirado do meio do arquivo, pronto para o decodificador.</summary>
public sealed record QuadroMov(byte[] Dados, bool H264, int Giro);

/// <summary>Faz a miniatura de um clipe H.265 ou H.264 no PC, lendo dele só o índice e um quadro.</summary>
public static class MiniaturaMov
{
    /// <summary>Imagem BMP com até <paramref name="lado"/> pontos no lado maior.</summary>
    [SupportedOSPlatform("windows")]
    public static byte[]? Fazer(QuadroMov q, int lado = 360)
    {
        using var d = new Decodificador(q.H264);
        var img = new Imagem();
        return d.DecodificarUnico(q.Dados, img) ? Reduzir(img, q.Giro, lado) : null;
    }

    /// <summary>Quase tudo preto, como o começo de muitos clipes.</summary>
    public static bool Escura(byte[] bmp)
    {
        long soma = 0;
        for (int i = 54; i + 3 < bmp.Length; i += 4) soma += bmp[i] + bmp[i + 1] + bmp[i + 2];
        return soma / 3.0 / ((bmp.Length - 54) / 4) < 10;
    }

    private static byte[] Reduzir(Imagem m, int giro, int lado)
    {
        bool deitar = giro is 90 or 270;
        int w = m.Largura, h = m.Altura, passo = Math.Max(1, Math.Max(w, h) / lado);
        int rw = w / passo, rh = h / passo, l = deitar ? rh : rw, a = deitar ? rw : rh;
        var bmp = new byte[54 + l * a * 4];
        (bmp[0], bmp[1], bmp[10], bmp[14], bmp[26], bmp[28]) = ((byte)'B', (byte)'M', 54, 40, 1, 32);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), l);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), -a); // negativo: de cima para baixo
        for (int y = 0; y < a; y++)
            for (int x = 0; x < l; x++)
            {
                var (ox, oy) = giro switch { 90 => (y, rh - 1 - x), 180 => (rw - 1 - x, rh - 1 - y), 270 => (rw - 1 - y, x), _ => (x, y) };
                int b = 0, g = 0, r = 0;
                for (int j = 0; j < passo; j++)
                    for (int i = 0, p = ((oy * passo + j) * w + ox * passo) * 4; i < passo; i++, p += 4)
                    { b += m.Bgra[p]; g += m.Bgra[p + 1]; r += m.Bgra[p + 2]; }
                int n = passo * passo, s = 54 + (y * l + x) * 4;
                (bmp[s], bmp[s + 1], bmp[s + 2], bmp[s + 3]) = ((byte)(b / n), (byte)(g / n), (byte)(r / n), 255);
            }
        return bmp;
    }
}
