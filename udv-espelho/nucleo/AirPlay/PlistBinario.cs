using System.Buffers.Binary;
using System.Text;
using Netimobiledevice.Plist;

namespace Nucleo.AirPlay;

/// <summary>
/// Leitor de plist binário. O da Netimobiledevice perde o bit mais alto dos números de 128 bits, e é assim que o iPhone
/// escreve metade dos números de fluxo: o vídeo sairia com a chave errada.
/// </summary>
internal static class PlistBinario
{
    public static PropertyNode Ler(byte[] d)
    {
        if (d.Length < 40) throw new InvalidDataException("Plist curto demais.");
        var fim = d.AsSpan(d.Length - 32);
        int tamPos = fim[6], tamRef = fim[7];
        int n = Inteiro(d, d.Length - 24, 8), raiz = Inteiro(d, d.Length - 16, 8), tabela = Inteiro(d, d.Length - 8, 8), visitas = 0;
        return Objeto(raiz, 0);

        PropertyNode Objeto(int i, int nivel)
        {
            if (nivel > 16 || ++visitas > 10_000 || i >= n) throw new InvalidDataException("Plist inválido.");
            int p = Inteiro(d, checked(tabela + i * tamPos), tamPos), tipo = Parte(d, p, 1)[0] >> 4, info = d[p++] & 15;
            switch (tipo)
            {
                case 0: return new BooleanNode(info == 9);
                case 1:
                    var b = Parte(d, p, info <= 4 ? 1 << info : throw new InvalidDataException("Plist inválido."));
                    ulong v = 0;
                    foreach (var x in b) v = v << 8 | x; // dos números de 128 bits ficam os 64 de baixo
                    return new IntegerNode(v);
                case 2: return new RealNode(info == 2 ? BinaryPrimitives.ReadSingleBigEndian(Parte(d, p, 4)) : BinaryPrimitives.ReadDoubleBigEndian(Parte(d, p, 8)));
                case 3: return new DateNode();
            }
            int c = info;
            if (info == 15)
            {
                int m = 1 << (Parte(d, p, 1)[0] & 15);
                c = Inteiro(d, p + 1, m);
                p += 1 + m;
            }
            switch (tipo)
            {
                case 4: return new DataNode(Parte(d, p, c).ToArray());
                case 5: return new StringNode(Encoding.ASCII.GetString(Parte(d, p, c)));
                case 6: return new StringNode(Encoding.BigEndianUnicode.GetString(Parte(d, p, checked(c * 2))));
                case 10:
                    var a = new ArrayNode();
                    for (int k = 0; k < c; k++) a.Add(Objeto(Inteiro(d, checked(p + k * tamRef), tamRef), nivel + 1));
                    return a;
                case 13:
                    var o = new DictionaryNode();
                    for (int k = 0; k < c; k++)
                        if (Objeto(Inteiro(d, checked(p + k * tamRef), tamRef), nivel + 1) is StringNode nome)
                            o[nome.Value] = Objeto(Inteiro(d, checked(p + (c + k) * tamRef), tamRef), nivel + 1);
                    return o;
                default: throw new InvalidDataException("Plist com um tipo desconhecido.");
            }
        }
    }

    private static ReadOnlySpan<byte> Parte(byte[] d, int p, int n) =>
        p >= 0 && n >= 0 && p <= d.Length - n ? d.AsSpan(p, n) : throw new InvalidDataException("Plist inválido.");

    private static int Inteiro(byte[] d, int p, int n)
    {
        ulong v = 0;
        foreach (var b in Parte(d, p, n is > 0 and <= 8 ? n : -1)) v = v << 8 | b;
        return v <= int.MaxValue ? (int)v : throw new InvalidDataException("Plist inválido.");
    }
}
