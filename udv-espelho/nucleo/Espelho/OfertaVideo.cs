using System.IO.Compression;
using System.Text;
using Netimobiledevice.Plist;

namespace Nucleo.Espelho;

/// <summary>
/// Monta a proposta de vídeo que o iPhone exige para começar a transmitir a tela.
/// Os campos e valores vêm do estudo publicado no projeto pymobiledevice3 (GPL-3.0).
/// </summary>
internal static class OfertaVideo
{
    private const string Recursos = "FLS;SW:1;";

    private static byte[] Varint(ulong v)
    {
        var b = new List<byte>();
        do { b.Add((byte)(v & 0x7F | (v > 0x7F ? 0x80u : 0))); v >>= 7; } while (v > 0);
        return [.. b];
    }

    private static byte[] N(int campo, ulong v) => [.. Varint((ulong)campo << 3), .. Varint(v)];
    private static byte[] B(int campo, byte[] v) => [.. Varint((ulong)campo << 3 | 2), .. Varint((ulong)v.Length), .. v];
    private static byte[] T(int campo, string v) => B(campo, Encoding.UTF8.GetBytes(v));

    private static byte[] Banco(ulong tipo, ulong f4, int pares)
    {
        var b = new List<byte>(N(1, tipo));
        for (int i = 0; i < pares; i++) b.AddRange(B(2, [.. N(1, 1), .. N(2, (ulong)(1 + i % 2)), .. N(3, 50115), .. N(4, 0)]));
        return [.. b, .. T(3, Recursos), .. N(4, f4)];
    }

    internal static byte[] Midia(uint sessao)
    {
        // O número da sessão ocupa sempre 5 bytes.
        var id = new byte[5];
        for (int i = 0; i < 5; i++) id[i] = (byte)(sessao >> (7 * i) & 0x7F | (i < 4 ? 0x80u : 0));
        byte[] video = [8, .. id, .. N(2, 0), .. B(3, Banco(123, 1, 4)), .. B(3, Banco(100, 14, 2)), .. N(7, 0), .. N(8, 63), .. N(10, 1), .. N(12, 1)];
        (ulong, ulong, ulong?)[] faixas =
        [
            (4074, 0, 16384), (0, 75_000_000, 524288), (0, 40_000_000, 12288), (16, 4100, null), (0, 20_000_000, 98304),
            (4, 6500, null), (0, 6_000_000, 131072), (0, 100_000_000, 1048576), (0, 60_000_000, 262144), (1, 299, null)
        ];
        var taxas = faixas.SelectMany(f => B(9, [.. N(1, f.Item1), .. N(2, f.Item2), .. f.Item3 is { } x ? N(3, x) : []]));
        return [.. N(1, 1), .. N(2, 1), .. B(5, video), .. T(6, "Viceroy 1.7.0"), .. N(8, 0), .. taxas,
            .. N(13, 17137042128614416384), .. N(14, 2), .. N(16, 0), .. N(18, 1)];
    }

    public static byte[] Montar(string chamada, uint sessao)
    {
        using var m = new MemoryStream();
        using (var z = new ZLibStream(m, CompressionLevel.SmallestSize, true)) z.Write(Midia(sessao));
        var d = new DictionaryNode
        {
            { "avcMediaStreamOptionRemoteEndpointInfo", new DataNode([.. N(1, 0), .. N(2, 1), .. T(3, "Mac15,9"), .. T(4, "2205.3.1"), .. T(5, "25F80")]) },
            { "avcMediaStreamNegotiatorMode", new IntegerNode(5) },
            { "avcMediaStreamNegotiatorMediaBlob", new DataNode(m.ToArray()) },
            { "avcMediaStreamOptionCallID", new StringNode(chamada) },
        };
        return PropertyList.SaveAsByteArray(d, PlistFormat.Binary);
    }
}
