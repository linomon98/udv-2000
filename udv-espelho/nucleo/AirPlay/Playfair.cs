// Tradução para C# da biblioteca playfair (EstebanKubata, GPLv3), na versão distribuída com o UxPlay.
// É o aperto de mão que o iPhone exige antes de mandar a tela para um receptor AirPlay.
// As tabelas ficam em playfair.bin, extraídas de omg_hax.h e omg_hax.c.
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Nucleo.AirPlay;

internal static class Playfair
{
    private static readonly byte[] T = Ler();
    private static readonly uint[] S5 = Palavras(93076, 256), S6 = Palavras(94100, 256), S7 = Palavras(95124, 256), S8 = Palavras(96148, 256), S9 = Palavras(97172, 1024);
    private const int ChaveMsg = 0, IvMsg = 576, S1 = 640, S2 = 10880, S3 = 47744, S4 = 51840, S10 = 88704, Sap = 92800;

    private static ReadOnlySpan<byte> Z => [0x1a, 0x64, 0xf9, 0x60, 0x6c, 0xe3, 0x01, 0xa9, 0x54, 0x48, 0x1b, 0xd4, 0xab, 0x81, 0xfc, 0xc6];
    private static ReadOnlySpan<byte> X => [0x8e, 0xba, 0x07, 0xcc, 0xb6, 0x5a, 0xf6, 0x20, 0x33, 0xcf, 0xf8, 0x42, 0xe5, 0xd5, 0x5a, 0x7d];
    private static ReadOnlySpan<byte> G => [0xd0, 0x04, 0xa9, 0x61, 0x6b, 0xa4, 0x00, 0x87, 0x68, 0x8b, 0x5f, 0x15, 0x15, 0x35, 0xd9, 0xa9];
    private static ReadOnlySpan<byte> Inicial => [0xDC, 0xDC, 0xF3, 0xB9, 0x0B, 0x74, 0xDC, 0xFB, 0x86, 0x7F, 0xF7, 0x60, 0x16, 0x72, 0x90, 0x51];
    private static ReadOnlySpan<byte> Mistura => [0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80, 0x1B, 0x36, 0x6C];
    private static ReadOnlySpan<byte> Fixo1 => [0xFA, 0x9C, 0xAD, 0x4D, 0x4B, 0x68, 0x26, 0x8C, 0x7F, 0xF3, 0x88, 0x99, 0xDE, 0x92, 0x2E, 0x95, 0x1E];
    private static ReadOnlySpan<byte> Fixo2 => [0xEC, 0x4E, 0x27, 0x5E, 0xFD, 0xF2, 0xE8, 0x30, 0x97, 0xAE, 0x70, 0xFB, 0xE0, 0x00, 0x3F, 0x1C, 0x39, 0x80];

    private static byte[] Ler()
    {
        using var s = typeof(Playfair).Assembly.GetManifestResourceStream("playfair.bin")!;
        var b = new byte[s.Length];
        s.ReadExactly(b);
        return b;
    }

    private static uint[] Palavras(int inicio, int n) => MemoryMarshal.Cast<byte, uint>(T.AsSpan(inicio, n * 4)).ToArray();

    /// <summary>Tira a chave do vídeo de dentro do <paramref name="ekey"/> (72 bytes), com a mensagem de 164 bytes do fp-setup.</summary>
    public static byte[] Abrir(ReadOnlySpan<byte> mensagem, ReadOnlySpan<byte> ekey)
    {
        Span<byte> sessao = stackalloc byte[16], bloco = stackalloc byte[16];
        ChaveSessao(mensagem, sessao);
        for (int i = 0; i < 16; i++) bloco[i] = (byte)(ekey[56 + i] ^ Z[i]);
        Ciclo(bloco, Expandir(sessao));
        var chave = new byte[16];
        for (int i = 0; i < 16; i++) chave[i] = (byte)(bloco[i] ^ ekey[16 + i] ^ X[i] ^ Z[i]);
        return chave;
    }

    /// <summary>Resposta fixa ao primeiro pedido de fp-setup, conforme o modo (0 a 3).</summary>
    public static byte[] Resposta(int modo) => T.AsSpan(101268 + modo * 142, 142).ToArray();

    private static uint[] Expandir(ReadOnlySpan<byte> material)
    {
        var saida = new uint[44];
        Span<byte> b = stackalloc byte[16];
        for (int i = 0; i < 16; i++) b[i] = (byte)(material[i] ^ G[i]);
        var w = MemoryMarshal.Cast<byte, uint>(b);
        for (int r = 0, t = 0; r < 11; r++, t += 4)
        {
            saida[r * 4] = w[0];
            b[0] ^= (byte)(Caixa(t, b[13]) ^ Mistura[r]);
            b[1] ^= Caixa(t + 1, b[14]);
            b[2] ^= Caixa(t + 2, b[15]);
            b[3] ^= Caixa(t + 3, b[12]);
            saida[r * 4 + 1] = w[1];
            w[1] ^= w[0];
            saida[r * 4 + 2] = w[2];
            w[2] ^= w[1];
            saida[r * 4 + 3] = w[3];
            w[3] ^= w[2];
        }
        return saida;

        static byte Caixa(int i, byte v) => T[S1 + 31 * i % 0x28 * 256 + v];
    }

    // As três permutações do original são a mesma: cada linha i%4 gira i%4 casas, trocando os valores por uma tabela.
    private static void Permutar(Span<byte> b, Func<int, byte, byte> tabela)
    {
        Span<byte> a = stackalloc byte[16];
        b.CopyTo(a);
        for (int i = 0; i < 16; i++) b[i] = tabela(i, a[(i + 12 * (i % 4)) % 16]);
    }

    private static void Ciclo(Span<byte> b, uint[] chave)
    {
        var w = MemoryMarshal.Cast<byte, uint>(b);
        for (int i = 0; i < 4; i++) w[i] ^= chave[40 + i];
        // Nesta primeira troca a tabela segue a posição de origem, não a de destino.
        PermutarInicial(b);
        for (int r = 0; r < 9; r++)
        {
            for (int i = 0; i < 4; i++)
            {
                uint v = w[i] ^ chave[(9 - r) * 4 + i];
                w[i] = S8[v & 255] ^ S7[v >> 8 & 255] ^ S6[v >> 16 & 255] ^ S5[v >> 24];
            }
            int rodada = 8 - r;
            Permutar(b, (i, v) => T[S4 + 71 * (rodada * 16 + i) % 144 * 256 + v]);
        }
        for (int i = 0; i < 4; i++) w[i] ^= chave[i];
    }

    private static void PermutarInicial(Span<byte> b)
    {
        Span<byte> a = stackalloc byte[16];
        b.CopyTo(a);
        for (int i = 0; i < 16; i++)
        {
            int de = (i + 12 * (i % 4)) % 16;
            b[i] = T[S3 + TabelaInicial[i] * 256 + a[de]];
        }
    }

    private static ReadOnlySpan<byte> TabelaInicial => [0, 5, 10, 15, 4, 9, 14, 3, 8, 13, 2, 7, 12, 1, 6, 11];

    private static void AbrirMensagem(ReadOnlySpan<byte> m, Span<byte> saida)
    {
        int modo = m[12];
        Span<byte> b = stackalloc byte[16];
        var w = MemoryMarshal.Cast<byte, uint>(b);
        for (int i = 0; i < 8; i++)
        {
            int bloco = modo == 3 ? 7 - i : i;
            m.Slice(0x10 * (bloco + 1), 16).CopyTo(b);
            for (int j = 0; j < 9; j++)
            {
                int bas = 0x80 - 0x10 * j;
                Permutar(b, (k, v) => (byte)(T[S2 + 97 * (bas + k) % 144 * 256 + v] ^ T[ChaveMsg + modo * 144 + bas + k]));
                for (int k = 0; k < 4; k++)
                    w[k] = S9[b[k * 4]] ^ S9[0x100 + b[k * 4 + 1]] ^ S9[0x200 + b[k * 4 + 2]] ^ S9[0x300 + b[k * 4 + 3]];
            }
            Permutar(b, (k, v) => T[S10 + k * 256 + v]);
            var anterior = bloco > 0 ? m.Slice(0x10 * bloco, 16) : T.AsSpan(IvMsg + modo * 16, 16);
            for (int k = 0; k < 16; k++) saida[0x10 * bloco + k] = (byte)(b[k] ^ anterior[k]);
        }
    }

    private static void ChaveSessao(ReadOnlySpan<byte> mensagem, Span<byte> chave)
    {
        Span<byte> s = stackalloc byte[320], md5 = stackalloc byte[16];
        s.Clear();
        Fixo1.CopyTo(s);
        AbrirMensagem(mensagem, s.Slice(0x11, 0x80));
        T.AsSpan(Sap + 0x80, 0x80).CopyTo(s[0x91..]);
        Fixo2.CopyTo(s[0x111..]);
        s[0x111 + 0x27] = 0x10;
        s[0x111 + 0x28] = 0x09;
        Inicial.CopyTo(chave);
        var w = MemoryMarshal.Cast<byte, uint>(chave);
        for (int r = 0; r < 5; r++)
        {
            var bloco = s.Slice(r * 64, 64);
            Md5Alterado(bloco, w, md5);
            HashSap(bloco, chave);
            for (int i = 0; i < 4; i++) w[i] += BinaryPrimitives.ReadUInt32LittleEndian(md5[(i * 4)..]);
        }
        for (int i = 0; i < 4; i++) w[i] = BinaryPrimitives.ReverseEndianness(w[i]);
        for (int i = 0; i < 16; i++) chave[i] ^= 121;
    }

    private static ReadOnlySpan<byte> Giros => [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];

    private static void Md5Alterado(ReadOnlySpan<byte> entrada, ReadOnlySpan<uint> k, Span<byte> saida)
    {
        Span<uint> p = stackalloc uint[16];
        MemoryMarshal.Cast<byte, uint>(entrada).CopyTo(p);
        uint a = k[0], b = k[1], c = k[2], d = k[3];
        for (int i = 0; i < 64; i++)
        {
            var (f, j) = (i / 16) switch
            {
                0 => ((b & c) | (~b & d), i),
                1 => ((b & d) | (c & ~d), 5 * i + 1),
                2 => (b ^ c ^ d, 3 * i + 5),
                _ => (c ^ (b | ~d), 7 * i),
            };
            uint z = a + BinaryPrimitives.ReverseEndianness(p[j % 16]) + (uint)(long)(4294967296.0 * Math.Abs(Math.Sin(i + 1)));
            z = uint.RotateLeft(z + f, Giros[i / 16 * 4 + i % 4]) + b;
            (a, d, c, b) = (d, c, b, z);
            if (i != 31) continue;
            Trocar(p, a, b, 0); Trocar(p, c, d, 0);
            for (int n = 4; n <= 12; n += 4) Trocar(p, a, b, n);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(saida, k[0] + a);
        BinaryPrimitives.WriteUInt32LittleEndian(saida[4..], k[1] + b);
        BinaryPrimitives.WriteUInt32LittleEndian(saida[8..], k[2] + c);
        BinaryPrimitives.WriteUInt32LittleEndian(saida[12..], k[3] + d);

        static void Trocar(Span<uint> p, uint x, uint y, int n)
        {
            int i = (int)(x >> n & 15), j = (int)(y >> n & 15);
            (p[i], p[j]) = (p[j], p[i]);
        }
    }

    private static void HashSap(ReadOnlySpan<byte> bloco, Span<byte> chave)
    {
        byte[] b0 = [0x96, 0x5F, 0xC6, 0x53, 0xF8, 0x46, 0xCC, 0x18, 0xDF, 0xBE, 0xB2, 0xF8, 0x38, 0xD7, 0xEC, 0x22, 0x03, 0xD1, 0x20, 0x8F];
        byte[] b1 = new byte[210], b3 = new byte[132];
        byte[] b2 = [0x43, 0x54, 0x62, 0x7A, 0x18, 0xC3, 0xD6, 0xB3, 0x9A, 0x56, 0xF6, 0x1C, 0x14, 0x3F, 0x0C, 0x1D, 0x3B, 0x36, 0x83, 0xB1, 0x39, 0x51, 0x4A, 0xAA, 0x09, 0x3E, 0xFE, 0x44, 0xAF, 0xDE, 0xC3, 0x20, 0x9D, 0x42, 0x3A];
        byte[] b4 = [0xED, 0x25, 0xD1, 0xBB, 0xBC, 0x27, 0x9F, 0x02, 0xA2, 0xA9, 0x11, 0x00, 0x0C, 0xB3, 0x52, 0xC0, 0xBD, 0xE3, 0x1B, 0x49, 0xC7];
        ReadOnlySpan<byte> usados = [18, 22, 23, 0, 5, 19, 32, 31, 10, 21, 30];

        for (int i = 0; i < 210; i++) b1[i] = bloco[(i % 64) ^ 3];
        for (int i = 0; i < 840; i++)
        {
            uint x = b1[(uint)(i - 155) % 210], y = b1[(uint)(i - 57) % 210], z = b1[(uint)(i - 13) % 210], w = b1[i % 210];
            b1[i % 210] = (byte)(Rol8(y, 5) + (Rol8(z, 3) ^ w) - Rol8(x, 7));
        }
        Embaralhar(new(b0), new(b1), new(b2), new(b3), new(b4));

        for (int i = 0; i < 16; i++) chave[i] = 0xE1;
        for (int i = 0; i < 11; i++) chave[i] = i == 3 ? (byte)0x3d : (byte)(chave[i] + b3[usados[i] * 4]);
        for (int i = 0; i < 20; i++) chave[i % 16] ^= b0[i];
        for (int i = 0; i < 35; i++) chave[i % 16] ^= b2[i];
        for (int i = 0; i < 210; i++) chave[i % 16] ^= b1[i];
        for (int i = 0; i < 256; i++)
        {
            int n = i % 16;
            uint x = chave[(n + 9) % 16], z = chave[(n + 11) % 16], w = chave[(n + 15) % 16];
            chave[n] = (byte)(Rol8(x, 1) ^ chave[n] ^ Rol8(z, 6) ^ Rol8(w, 5));
        }
    }

    /// <summary>Bytes lidos como números sem sinal de 32 bits, para as contas darem o mesmo que em C.</summary>
    private readonly struct Bytes(byte[] b)
    {
        public uint this[uint i] { get => b[i]; set => b[i] = (byte)value; }
    }

    private static uint Rol8(uint v, int n) => (byte)(v << n) | (uint)(byte)v >> (8 - n);
    private static uint Rol8x(uint v, int n) => (uint)(byte)v << n | (uint)(byte)v >> (8 - n);
    private static uint Dir8(uint v, uint n) => n == 0 ? 0 : (uint)(byte)v >> (int)n | (uint)(byte)v << (int)(8 - n);
    private static uint Esq8(uint v, uint n) => n == 0 ? 0 : (byte)(v << (int)n) | (uint)(byte)v >> (int)(8 - n);
    private static uint Esq32(uint v, uint n) => n == 0 ? 0 : (uint)(byte)v << (int)n ^ (uint)(byte)v >> (int)(8 - n);

    // Tradução linha a linha de garble(), de hand_garble.c. Conferida contra o original com entradas aleatórias.
    private static void Embaralhar(Bytes b0, Bytes b1, Bytes b2, Bytes b3, Bytes b4)
    {
uint tmp, tmp2, tmp3;
        uint A, B, C, D, E, M, J, G, F, H, K, R, S, T, U, V, W, X, Y, Z;
        b2[12] = 0x14 + (((b1[64] & 92) | ((b1[99] / 3) & 35)) & b4[Rol8x(b4[(b1[206] % 21)],4) % 21]);
        b1[4] = (b1[99] / 5) * (b1[99] / 5) * 2;
        b2[34] = 0xb8;
        b1[153] ^= (b2[b1[203] % 35] * b2[b1[203] % 35] * b1[190]);
        b0[3] -= (((b4[b1[205] % 21]>>1) & 80) | 0xe6440u);
        b0[16] = 0x93;
        b0[13] = 0x62;
        b1[33] -= (b4[b1[36] % 21] & 0xf6);
        tmp2 = b2[b1[67] % 35];
        b2[12] = 0x07;
        tmp = b0[b1[181] % 20];
        b1[2] -= 3136;
        b0[19] = b4[b1[58] % 21];
        b3[0] = 92 - b2[b1[32] % 35];
        b3[4] = b2[b1[15] % 35] + 0x9e;
        b1[34] += (b4[((b2[b1[15] % 35] + 0x9e) & 0xff) % 21] / 5);
        b0[19] += 0xfffffee6 - ((b0[b3[4] % 20]>>1) & 102);
        b1[15] = (3*(((b1[72] >> (int)(b4[b1[190] % 21] & 7)) ^ (b1[72] << (int)((7 - (b4[b1[190] % 21]-1)&7)))) - (3*b4[b1[126] % 21]))) ^ b1[15];
        b0[15] ^= b2[b1[181] % 35] * b2[b1[181] % 35] * b2[b1[181] % 35];
        b2[4] ^= b1[202]/3;
        A = 92 - b0[b3[0] % 20];
        E = (A & 0xc6) | (~b1[105] & 0xc6) | (A & (~b1[105]));
        b2[1] += (E*E*E);
        b0[19] ^= ((224 | (b4[b1[92] % 21] & 27)) * b2[b1[41] % 35]) / 3;
        b1[140] += Dir8(92, b1[5] & 7);
        b2[12] += ((((~b1[4]) ^ b2[b1[12] % 35]) | b1[182]) & 192) | (((~b1[4]) ^ b2[b1[12] % 35]) & b1[182]);
        b1[36] += 125;
        b1[124] = Rol8x((((74 & b1[138]) | ((74 | b1[138]) & b0[15])) & b0[b1[43] % 20]) | (((74 & b1[138]) | ((74 | b1[138]) & b0[15]) | b0[b1[43] % 20]) & 95), 4);
        b3[8] = ((((b0[b3[4] % 20] & 95)) & ((b4[b1[68] % 21] & 46) << 1)) | 16) ^ 92;
        A = b1[177] + b4[b1[79] % 21];
        D = (((A >> 1) | ((3 * b1[148]) / 5)) & b2[1]) | ((A >> 1) & ((3 * b1[148])/5));
        b3[12] =  ((0xFFFFFFDEu - D));
        A = 8 - ((b2[22] & 7));
        B = (b1[33] >> (int)(A & 7));
        C = b1[33] << (int)(b2[22] & 7);
        b2[16] += ((b2[b3[0] % 35] & 159) | b0[b3[4] % 20] | 8) - ((B^C) | 128);
        b0[14] ^= b2[b3[12] % 35];
        A = Esq8(b4[b0[b1[201] % 20] % 21], ((b2[b1[112] % 35] << 1) & 7));
        D = (b0[b1[208] % 20] & 131) | (b0[b1[164] % 20] & 124);
        b1[19] += (A & (D/5)) | ((A | (D/5)) & 37);
        b2[8] = Dir8(140, ((b4[b1[45] % 21] + 92) * (b4[b1[45] % 21] + 92)) & 7);
        b1[190] = 56;
        b2[8] ^= b3[0];
        b1[53] = ~((b0[b1[83] % 20] | 204)/5);
        b0[13] += b0[b1[41] % 20];
        b0[10] = ((b2[b3[0] % 35] & b1[2]) | ((b2[b3[0] % 35] | b1[2]) & b3[12])) / 15;
        A = (((56 | (b4[b1[2] % 21] & 68)) | b2[b3[8] % 35]) & 42) | (((b4[b1[2] % 21] & 68) | 56) & b2[b3[8] % 35]);
        b3[16] = (A*A) + 110;
        b3[20] = 202 - b3[16];
        b3[24] = b1[151];
        b2[13] ^= b4[b3[0] % 21];
        B = ((b2[b1[179] % 35] - 38) & 177) | (b3[12] & 177);
        C = ((b2[b1[179] % 35] - 38)) & b3[12];
        b3[28] = 30 + ((B | C) * (B | C));
        b3[32] = b3[28] + 62;
        A = ((b3[20] + (b3[0] & 74)) | ~b4[b3[0] % 21]) & 121;
        B = ((b3[20] + (b3[0] & 74)) & ~b4[b3[0] % 21]);
        tmp3 = (A|B);
        C = ((((A|B) ^ 0xffffffa6) | b3[0]) & 4) | (((A|B) ^ 0xffffffa6) & b3[0]);
        b1[47] = (b2[b1[89] % 35] + C) ^ b1[47];
        b3[36] = ((Rol8((tmp & 179) + 68, 2) & b0[3]) | (tmp2 & ~b0[3])) - 15;
        b1[123] ^= 221;
        A = ((b4[b3[0] % 21]) / 3) - b2[b3[4] % 35];
        C = (((b3[0] & 163) + 92) & 246) | (b3[0] & 92);
        E = ((C | b3[24]) & 54) | (C & b3[24]);
        b3[40] = A - E;
        b3[44] = tmp3 ^ 81 ^ (((b3[0] >> 1) & 101) + 26);
        b3[48] = b2[b3[4] % 35] & 27;
        b3[52] = 27;
        b3[56] = 199;
        b3[64] = b3[4] + (((((((b3[40] | b3[24]) & 177) | (b3[40] & b3[24])) & ((((b4[b3[0] % 20] & 177) | 176)) | ((b4[b3[0] % 21]) & ~3u))) | ((((b3[40] & b3[24]) | ((b3[40] | b3[24]) & 177)) & 199) | ((((b4[b3[0] % 21] & 1) + 176) | (b4[b3[0] % 21] & ~3u)) & b3[56]))) & (~b3[52])) | b3[48]);
        b2[33] ^= b1[26];
        b1[106] ^= b3[20] ^ 133;
        b2[30] = ((b3[64] / 3) - (275 | (b3[0] & 247))) ^ b0[b1[122] % 20];
        b1[22] = (b2[b1[90] % 35] & 95) | 68;
        A = (b4[b3[36] % 21] & 184) | (b2[b3[44] % 35] & ~184u);
        b2[18] += ((A*A*A) >> 1);
        b2[5] -= b4[b1[92] % 21];
        A = (((b1[41] & ~24u)|(b2[b1[183] % 35] & 24)) & (b3[16] + 53)) | (b3[20] & b2[b3[20] % 35]);
        B = (b1[17] & (~b3[44])) | (b0[b1[59] % 20] & b3[44]);
        b2[18] ^= (A*B);
        A = Dir8(b1[11], b2[b1[28] % 35] & 7) & 7;
        B = (((b0[b1[93] % 20] & ~b0[14]) | (b0[14] & 150)) & ~28u) | (b1[7] & 28);
        b2[22] = (((((B | Esq8(b2[b3[0] % 35], A)) & b2[33]) | (B & Esq8(b2[b3[0] % 35], A))) + 74) & 0xff);
        A = b4[(b0[b1[39] % 20] ^ 217) % 21];
        b0[15] -= ((((b3[20] | b3[0]) & 214) | (b3[20] & b3[0])) & A) | ((((b3[20] | b3[0]) & 214) | (b3[20] & b3[0]) | A) & b3[32]);
        B = (((b2[b1[57] % 35] & b0[b3[64] % 20]) | ((b0[b3[64] % 20] | b2[b1[57] % 35]) & 95) | (b3[64] & 45) | 82) & 32);
        C = ((b2[b1[57] % 35] & b0[b3[64] % 20]) | ((b2[b1[57] % 35] | b0[b3[64] % 20]) & 95)) & ((b3[64] & 45) | 82);
        D = ((((b3[0]/3) - (b3[64]|b1[22]))) ^ (b3[28] + 62) ^ ((B|C)));
        T = b0[(D & 0xff) % 20];
        b3[68] = (b0[b1[99] % 20] * b0[b1[99] % 20] * b0[b1[99] % 20] * b0[b1[99] % 20]) | b2[b3[64] % 35];
        U = b0[b1[50] % 20];
        W = b2[b1[138] % 35];
        X = b4[b1[39] % 21];
        Y = b0[b1[4] % 20];
        Z = b4[b1[202] % 21];
        V = b0[b1[151] % 20];
        S = b2[b1[14] % 35];
        R = b0[b1[145] % 20];
        A = (b2[b3[68] % 35] & b0[b1[209] % 20]) | ((b2[b3[68] % 35] | b0[b1[209] % 20]) & 24);
        B = Esq8(b4[b1[127] % 21], b2[b3[68] % 35] & 7);
        C = (A & b0[10]) | (B & ~b0[10]);
        D = 7 ^ (b4[b2[b3[36] % 35] % 21] << 1);
        b3[72] = (C & 71) | (D & ~71u);
        b2[2] += (((b0[b3[20] % 20] << 1) & 159) | (b4[b1[190] % 21] & ~159u)) & ((((b4[b3[64] % 21] & 110) | (b0[b1[25] % 20] & ~110u)) & ~150u) | (b1[25] & 150));
        b2[14] -= ((b2[b3[20] % 35] & (b3[72] ^ b2[b1[100] % 35])) & ~34u) | (b1[97] & 34);
        b0[17] = 115;
        b1[23] ^= ((((((b4[b1[17] % 21] | b0[b3[20] % 20]) & b3[72]) | (b4[b1[17] % 21] & b0[b3[20] % 20])) & (b1[50]/3)) |
                         ((((b4[b1[17] % 21] | b0[b3[20] % 20]) & b3[72]) | (b4[b1[17] % 21] & b0[b3[20] % 20]) | (b1[50] / 3)) & 246)) << 1);
        b0[13] = ((((((b0[b3[40] % 20] | b1[10]) & 82) | (b0[b3[40] % 20] & b1[10])) & 209) |
                        ((b0[b1[39] % 20] << 1) & 46)) >> 1);
        b2[33] -= b1[113] & 9;
        b2[28] -= ((((2 | (b1[110] & 222)) >> 1) & ~223u) | (b3[20] & 223));
        J = Esq8((V | Z), (U & 7));
        A = (b2[16] & T) | (W & (~b2[16]));
        B = (b1[33] & 17) | (X & ~17u);
        E = ((Y | ((A+B) / 5)) & 147) |
           (Y & ((A+B) / 5));
        M = (b3[40] & b4[((b3[8] + J + E) & 0xff) % 21]) |
           ((b3[40] | b4[((b3[8] + J + E) & 0xff) % 21]) & b2[23]);
        b0[15] = (((b4[b3[20] % 21] - 48) & (~b1[184])) | ((b4[b3[20] % 21] - 48) & 189) | (189 & ~b1[184])) & (M*M*M);
        b2[22] += b1[183];
        b3[76] = (3 * b4[b1[1] % 21]) ^ b3[0];
        A = b2[((b3[8] + (J + E)) & 0xff) % 35];
        F = (((b4[b1[178] % 21] & A) | ((b4[b1[178] % 21] | A) & 209)) * b0[b1[13] % 20]) * (b4[b1[26] % 21] >> 1);
        G = (F + 0x733ffff9) * 198 - (((F + 0x733ffff9) * 396 + 212) & 212) + 85;
        b3[80] = b3[36] + (G ^ 148) + ((G ^ 107) << 1) - 127;
        b3[84] = ((b2[b3[64] % 35]) & 245) | (b2[b3[20] % 35] & 10);
        A = b0[b3[68] % 20] | 81;
        b2[18] -= ((A*A*A) & ~b0[15]) | ((b3[80] / 15) & b0[15]);
        b3[88] = b3[8] + J + E - b0[b1[160] % 20] + (b4[b0[((b3[8] + J + E) & 255) % 20] % 21] / 3);
        B = ((R ^ b3[72]) & ~198u) | ((S * S) & 198);
        F = (b4[b1[69] % 21] & b1[172]) | ((b4[b1[69] % 21] | b1[172] ) & ((b3[12] - B) + 77));
        b0[16] = 147 - ((b3[72] & ((F & 251) | 1)) | (((F & 250) | b3[72]) & 198));
        C = (b4[b1[168] % 21] & b0[b1[29] % 20] & 7) | ((b4[b1[168] % 21] | b0[b1[29] % 20]) & 6);
        F = (b4[b1[155] % 21] & b1[105]) | ((b4[b1[155] % 21] | b1[105]) & 141);
        b0[3] -= b4[Esq32(F, C) % 21];
        b1[5] = Dir8(b0[12], ((b0[b1[61] % 20] / 5) & 7)) ^ (((~b2[b3[84] % 35]) & 0xffffffff) / 5);
        b1[198] += b1[3];
        A = (162 | b2[b3[64] % 35]);
        b1[164] += ((A*A)/5);
        G = Dir8(139, (b3[80] & 7));
        C = ((b4[b3[64] % 21] * b4[b3[64] % 21] * b4[b3[64] % 21]) & 95) | (b0[b3[40] % 20] & ~95u);
        b3[92] = (G & 12) | (b0[b3[20] % 20] & 12) | (G & b0[b3[20] % 20]) | C;
        b2[12] += ((b1[103] & 32) | (b3[92] & ((b1[103] | 60))) | 16)/3;
        b3[96] = b1[143];
        b3[100] = 27;
        b3[104] = (((b3[40] & ~b2[8]) | (b1[35] & b2[8])) & b3[64]) ^ 119;
        b3[108] = 238 & ((((b3[40] & ~b2[8]) | (b1[35] & b2[8])) & b3[64]) << 1);
        b3[112] = (~b3[64] & (b3[84] / 3)) ^ 49;
        b3[116] = 98 & ((~b3[64] & (b3[84] / 3)) << 1);
        A = (b1[35] & b2[8]) | (b3[40] & ~b2[8]);
        B = (A & b3[64]) | (((b3[84] / 3) & ~b3[64]));
        b1[143] = b3[96] - ((B & (86 + ((b1[172] & 64) >> 1))) | (((((b1[172] & 65) >> 1) ^ 86) | ((~b3[64] & (b3[84] / 3)) | (((b3[40] & ~b2[8]) | (b1[35] & b2[8])) & b3[64]))) & b3[100]));
        b2[29] = 162;
        A = ((((b4[b3[88] % 21]) & 160) | (b0[b1[125] % 20] & 95)) >> 1);
        B = b2[b1[149] % 35] ^ (b1[43] * b1[43]);
        b0[15] += (B&A) | ((A|B) & 115);
        b3[120] = b3[64] - b0[b3[40] % 20];
        b1[95] = b4[b3[20] % 21];
        A = Dir8(b2[b3[80] % 35], (b2[b1[17] % 35] * b2[b1[17] % 35] * b2[b1[17] % 35]) & 7);
        b0[7] -= (A*A);
        b2[8] = b2[8] - b1[184] + (b4[b1[202] % 21] * b4[b1[202] % 21] * b4[b1[202] % 21]);
        b0[16] = (b2[b1[102] % 35] << 1) & 132;
        b3[124] = (b4[b3[40] % 21] >> 1) ^ b3[68];
        b0[7] -= (b0[b1[191] % 20] - (((b4[b1[80] % 21] << 1) & ~177u) | (b4[b4[b3[88] % 21] % 21] & 177)));
        b0[6] = b0[b1[119] % 20];
        A = (b4[b1[190] % 21] & ~209u) | (b1[118] & 209);
        B = b0[b3[120] % 20] * b0[b3[120] % 20];
        b0[12] = (b0[b3[84] % 20] ^ (b2[b1[71] % 35] + b2[b1[15] % 35])) & ((A & B) | ((A | B) & 27));
        B = (b1[32] & b2[b3[88] % 35]) | ((b1[32] | b2[b3[88] % 35]) & 23);
        D = (((b4[b1[57] % 21] * 231) & 169) | (B & 86));
        F = (((b0[b1[82] % 20] & ~29u) | (b4[b3[124] % 21] & 29)) & 190) | (b4[(D/5) % 21] & ~190u);
        H = b0[b3[40] % 20] * b0[b3[40] % 20] * b0[b3[40] % 20];
        K = (H & b1[82]) | (H & 92) | (b1[82] & 92);
        b3[128] = ((F & K) | ((F | K) & 192)) ^ (D/5);
        b2[25] ^= ((b0[b3[120] % 20] << 1) * b1[5]) - (Esq8(b3[76], (b4[b3[124] % 21] & 7)) & (b3[20] + 110));
    }
}
