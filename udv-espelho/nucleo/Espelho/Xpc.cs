using System.Buffers.Binary;
using System.Text;

namespace Nucleo.Espelho;

/// <summary>
/// Mensagens XPC da Apple. Correspondência de tipos: long = INT64, ulong = UINT64, Guid = UUID,
/// Dictionary&lt;string, object?&gt; = dicionário, List&lt;object?&gt; = lista.
/// </summary>
internal static class Xpc
{
    public const uint Sempre = 1, TemDados = 0x100, QuerResposta = 0x10000, Inicio = 0x400000;
    private const uint MarcaPacote = 0x29B00B92, MarcaCorpo = 0x42133742;
    public const int Cabecalho = 24;

    public static byte[] Pacote(uint marcas, ulong id, Dictionary<string, object?>? corpo)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(MarcaPacote);
        w.Write(marcas);
        w.Write(0UL);
        w.Write(id);
        if (corpo != null)
        {
            w.Write(MarcaCorpo);
            w.Write(5u);
            Escrever(w, corpo);
        }
        var b = m.ToArray();
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(8), (ulong)(b.Length - Cabecalho));
        return b;
    }

    public static long Tamanho(ReadOnlySpan<byte> cab) =>
        BinaryPrimitives.ReadUInt32LittleEndian(cab) != MarcaPacote ? throw new InvalidDataException("Mensagem inesperada do iPhone.")
        : Cabecalho + checked((long)BinaryPrimitives.ReadUInt64LittleEndian(cab[8..]));

    public static object? Ler(ReadOnlySpan<byte> pacote)
    {
        var d = pacote[Cabecalho..];
        if (d.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(d) != MarcaCorpo) return null;
        d = d[8..];
        return LerValor(ref d, 0);
    }

    private static void Preencher(BinaryWriter w, int n) { for (; n % 4 != 0; n++) w.Write((byte)0); }

    private static void Escrever(BinaryWriter w, object? v)
    {
        switch (v)
        {
            case null: w.Write(0x1000u); break;
            case bool b: w.Write(0x2000u); w.Write(b ? 1u : 0u); break;
            case long l: w.Write(0x3000u); w.Write(l); break;
            case ulong u: w.Write(0x4000u); w.Write(u); break;
            case double f: w.Write(0x5000u); w.Write(f); break;
            case byte[] a: w.Write(0x8000u); w.Write((uint)a.Length); w.Write(a); Preencher(w, a.Length); break;
            case string s:
                var t = Encoding.UTF8.GetBytes(s + "\0");
                w.Write(0x9000u); w.Write((uint)t.Length); w.Write(t); Preencher(w, t.Length);
                break;
            case Guid g: w.Write(0xA000u); w.Write(g.ToByteArray(bigEndian: true)); break;
            case List<object?> l: Conjunto(w, 0xE000, l.Count, () => { foreach (var x in l) Escrever(w, x); }); break;
            case Dictionary<string, object?> d:
                Conjunto(w, 0xF000, d.Count, () =>
                {
                    foreach (var (k, x) in d)
                    {
                        var c = Encoding.UTF8.GetBytes(k + "\0");
                        w.Write(c); Preencher(w, c.Length);
                        Escrever(w, x);
                    }
                });
                break;
            default: throw new NotSupportedException(v.GetType().Name);
        }
    }

    private static void Conjunto(BinaryWriter w, uint tipo, int quantos, Action itens)
    {
        w.Write(tipo);
        var pos = w.BaseStream.Position;
        w.Write(0u);
        w.Write((uint)quantos);
        itens();
        var fim = w.BaseStream.Position;
        w.BaseStream.Position = pos;
        w.Write((uint)(fim - pos - 4));
        w.BaseStream.Position = fim;
    }

    private static uint U32(ref ReadOnlySpan<byte> d) { var v = BinaryPrimitives.ReadUInt32LittleEndian(d); d = d[4..]; return v; }
    private static ReadOnlySpan<byte> Tirar(ref ReadOnlySpan<byte> d, int n) { var r = d[..n]; d = d[n..]; return r; }
    private static ReadOnlySpan<byte> TirarAlinhado(ref ReadOnlySpan<byte> d, int n)
    {
        var r = Tirar(ref d, n);
        d = d[Math.Min(d.Length, (4 - n % 4) % 4)..];
        return r;
    }

    private static object? LerValor(ref ReadOnlySpan<byte> d, int nivel)
    {
        if (nivel > 64) throw new InvalidDataException("Mensagem do iPhone com níveis demais.");
        var tipo = U32(ref d);
        switch (tipo)
        {
            case 0x1000: return null;
            case 0x2000: return U32(ref d) != 0;
            case 0x3000: return BinaryPrimitives.ReadInt64LittleEndian(Tirar(ref d, 8));
            case 0x4000: return BinaryPrimitives.ReadUInt64LittleEndian(Tirar(ref d, 8));
            case 0x5000: return BinaryPrimitives.ReadDoubleLittleEndian(Tirar(ref d, 8));
            case 0x7000: return DateTime.UnixEpoch.AddTicks(BinaryPrimitives.ReadInt64LittleEndian(Tirar(ref d, 8)) / 100);
            case 0x8000: return TirarAlinhado(ref d, checked((int)U32(ref d))).ToArray();
            case 0x9000: return Encoding.UTF8.GetString(TirarAlinhado(ref d, checked((int)U32(ref d)))).TrimEnd('\0');
            case 0xA000: return new Guid(Tirar(ref d, 16), bigEndian: true);
            case 0xE000 or 0xF000:
                var corpo = Tirar(ref d, checked((int)U32(ref d)));
                var n = U32(ref corpo);
                if (tipo == 0xE000)
                {
                    var l = new List<object?>();
                    for (uint i = 0; i < n; i++) l.Add(LerValor(ref corpo, nivel + 1));
                    return l;
                }
                var m = new Dictionary<string, object?>();
                for (uint i = 0; i < n; i++)
                {
                    int z = corpo.IndexOf((byte)0);
                    if (z < 0) throw new InvalidDataException("Mensagem do iPhone cortada.");
                    var k = Encoding.UTF8.GetString(TirarAlinhado(ref corpo, z + 1)[..z]);
                    m[k] = LerValor(ref corpo, nivel + 1);
                }
                return m;
            default: throw new InvalidDataException($"Tipo de dado desconhecido vindo do iPhone (0x{tipo:X}).");
        }
    }
}

internal static class XpcExtensoes
{
    public static Dictionary<string, object?>? Dic(this Dictionary<string, object?>? d, string k) => d?.GetValueOrDefault(k) as Dictionary<string, object?>;

    public static long Num(this Dictionary<string, object?>? d, string k) => d?.GetValueOrDefault(k) switch
    {
        long l => l, ulong u => (long)u, double f => (long)f, string s when long.TryParse(s, out var n) => n, _ => 0
    };
}
