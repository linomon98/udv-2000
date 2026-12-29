using System.Numerics;
using System.Security.Cryptography;

namespace Nucleo.AirPlay;

/// <summary>
/// X25519 (RFC 7748) e Ed25519 (RFC 8032), que o .NET não traz prontos.
/// Não protege contra medição de tempo: serve para o pareamento sem senha do AirPlay, não para guardar segredos.
/// </summary>
internal static class Curvas
{
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
    private static readonly BigInteger L = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
    private static readonly BigInteger D = M(-121665 * Inv(121666)), RaizMenosUm = BigInteger.ModPow(2, (P - 1) / 4, P);
    private static readonly Ponto Base = Ler(Convert.FromHexString("5866666666666666666666666666666666666666666666666666666666666666"))!.Value;

    private readonly record struct Ponto(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

    private static BigInteger M(BigInteger v) { v %= P; return v.Sign < 0 ? v + P : v; }
    private static BigInteger Inv(BigInteger v) => BigInteger.ModPow(M(v), P - 2, P);
    private static BigInteger Num(ReadOnlySpan<byte> b) => new(b, true);
    private static byte[] Bytes(BigInteger v) { var b = new byte[32]; v.TryWriteBytes(b, out _, true); return b; }

    public static byte[] X25519(ReadOnlySpan<byte> segredo, ReadOnlySpan<byte> u)
    {
        Span<byte> k = stackalloc byte[32], up = stackalloc byte[32];
        segredo.CopyTo(k); u.CopyTo(up);
        k[0] &= 248; k[31] = (byte)(k[31] & 127 | 64); up[31] &= 127;
        BigInteger e = Num(k), x1 = M(Num(up)), x2 = 1, z2 = 0, x3 = x1, z3 = 1;
        for (int t = 254; t >= 0; t--)
        {
            bool bit = !(e >> t).IsEven;
            if (bit) (x2, x3, z2, z3) = (x3, x2, z3, z2);
            BigInteger a = x2 + z2, b = x2 - z2, aa = M(a * a), bb = M(b * b), c = aa - bb, da = M((x3 - z3) * a), cb = M((x3 + z3) * b);
            x3 = M((da + cb) * (da + cb)); z3 = M(x1 * M((da - cb) * (da - cb)));
            x2 = M(aa * bb); z2 = M(c * (aa + 121665 * c));
            if (bit) (x2, x3, z2, z3) = (x3, x2, z3, z2);
        }
        return Bytes(M(x2 * Inv(z2)));
    }

    public static byte[] X25519Publica(ReadOnlySpan<byte> segredo)
    {
        Span<byte> nove = stackalloc byte[32];
        nove.Clear();
        nove[0] = 9;
        return X25519(segredo, nove);
    }

    private static Ponto Somar(Ponto p, Ponto q)
    {
        BigInteger a = M((p.Y - p.X) * (q.Y - q.X)), b = M((p.Y + p.X) * (q.Y + q.X)), c = M(2 * p.T * M(q.T * D)), d = M(2 * p.Z * q.Z);
        BigInteger e = b - a, f = d - c, g = d + c, h = b + a;
        return new(M(e * f), M(g * h), M(f * g), M(e * h));
    }

    private static Ponto Vezes(BigInteger k, Ponto p)
    {
        var r = new Ponto(0, 1, 1, 0);
        for (; k > 0; k >>= 1, p = Somar(p, p)) if (!k.IsEven) r = Somar(r, p);
        return r;
    }

    private static byte[] Escrever(Ponto p)
    {
        var iz = Inv(p.Z);
        var b = Bytes(M(p.Y * iz));
        if (!M(p.X * iz).IsEven) b[31] |= 0x80;
        return b;
    }

    private static Ponto? Ler(ReadOnlySpan<byte> dados)
    {
        var b = dados.ToArray();
        bool impar = b[31] > 127;
        b[31] &= 127;
        var y = Num(b);
        if (y >= P) return null;
        BigInteger y2 = M(y * y), x2 = M((y2 - 1) * Inv(D * y2 + 1)), x = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (M(x * x) != x2) x = M(x * RaizMenosUm);
        if (M(x * x) != x2 || (x.IsZero && impar)) return null;
        if (x.IsEven == impar) x = P - x;
        return new(x, y, 1, M(x * y));
    }

    private static BigInteger Hash(params ReadOnlySpan<byte[]> partes)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        foreach (var p in partes) h.AppendData(p);
        return Num(h.GetHashAndReset()) % L;
    }

    private static (BigInteger, byte[]) Abrir(byte[] semente)
    {
        var h = SHA512.HashData(semente);
        h[0] &= 248; h[31] = (byte)(h[31] & 127 | 64);
        return (Num(h.AsSpan(0, 32)), h[32..]);
    }

    public static byte[] Ed25519Publica(byte[] semente) => Escrever(Vezes(Abrir(semente).Item1, Base));

    public static byte[] Assinar(byte[] semente, byte[] mensagem)
    {
        var (a, prefixo) = Abrir(semente);
        var publica = Escrever(Vezes(a, Base));
        var r = Hash(prefixo, mensagem);
        var pr = Escrever(Vezes(r, Base));
        return [.. pr, .. Bytes((r + Hash(pr, publica, mensagem) * a) % L)];
    }

    public static bool Conferir(byte[] publica, byte[] mensagem, byte[] assinatura)
    {
        if (Ler(publica) is not { } a || Ler(assinatura.AsSpan(0, 32)) is not { } r) return false;
        var s = Num(assinatura.AsSpan(32, 32));
        return s < L && Escrever(Vezes(s, Base)).AsSpan().SequenceEqual(Escrever(Somar(r, Vezes(Hash(assinatura[..32], publica, mensagem), a))));
    }
}

/// <summary>AES-CTR contínuo: a sequência não recomeça entre um pacote e outro.</summary>
internal sealed class AesCtr : IDisposable
{
    private readonly Aes _aes = Aes.Create();
    private readonly byte[] _contador, _blocos = new byte[16 * 1024], _fluxo = new byte[16 * 1024];
    private int _pos;

    public AesCtr(ReadOnlySpan<byte> chave, ReadOnlySpan<byte> inicio)
    {
        _aes.Key = chave.ToArray();
        _contador = inicio.ToArray();
        _pos = _fluxo.Length;
    }

    public void Aplicar(Span<byte> d)
    {
        while (d.Length > 0)
        {
            if (_pos == _fluxo.Length)
            {
                for (int b = 0; b < _blocos.Length; b += 16)
                {
                    _contador.CopyTo(_blocos, b);
                    for (int i = 15; i >= 0 && ++_contador[i] == 0; i--) { }
                }
                _aes.EncryptEcb(_blocos, _fluxo, PaddingMode.None);
                _pos = 0;
            }
            int n = Math.Min(d.Length, _fluxo.Length - _pos);
            for (int i = 0; i < n; i++) d[i] ^= _fluxo[_pos + i];
            _pos += n;
            d = d[n..];
        }
    }

    public void Dispose() => _aes.Dispose();
}
