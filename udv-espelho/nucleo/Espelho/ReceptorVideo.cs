using System.Buffers.Binary;

namespace Nucleo.Espelho;

/// <summary>Um quadro comprimido (HEVC, com os separadores 00 00 00 01) pronto para o decodificador.</summary>
public sealed record QuadroVideo(byte[] Dados, bool Chave);

/// <summary>Junta os pacotes RTP em quadros HEVC (RFC 7798) e descarta os incompletos.</summary>
internal sealed class MontadorHevc
{
    // Rodapé próprio da Apple no fim de cada fatia; não faz parte do vídeo.
    private static readonly byte[] Rodape = Convert.FromHexString("04F00AC0000003000004EC0AB003");
    private static readonly byte[] Separador = [0, 0, 0, 1], FimDeQuadro = [0, 0, 0, 1, 0x46, 0x01, 0x50];
    private readonly List<byte> _fragmento = [], _quadro = [];
    private bool _chave, _estragado, _esperaChave = true;
    private int _ultimo = -1;

    public uint MaiorSequencia { get; private set; }
    public long Recebidos { get; private set; }
    public long Descartados { get; private set; }

    /// <summary>Devolve o quadro quando ele se completa. <paramref name="pedirChave"/> indica que algo se perdeu.</summary>
    public QuadroVideo? Receber(ReadOnlySpan<byte> p, out bool pedirChave)
    {
        pedirChave = false;
        if (p.Length < 12 || p[0] >> 6 != 2 || (p[1] & 0x7F) is >= 64 and <= 95) return null; // RTCP no mesmo canal
        int cab = 12 + (p[0] & 15) * 4;
        if ((p[0] & 0x10) != 0)
        {
            if (p.Length < cab + 4) return null;
            cab += 4 + BinaryPrimitives.ReadUInt16BigEndian(p[(cab + 2)..]) * 4;
        }
        if (p.Length < cab) return null;
        bool ultimoDoQuadro = (p[1] & 0x80) != 0;
        int seq = BinaryPrimitives.ReadUInt16BigEndian(p[2..]);
        var d = p[cab..];
        if ((p[0] & 0x20) != 0 && d.Length > 0) d = d[..Math.Max(0, d.Length - d[^1])];

        Recebidos++;
        if (_ultimo >= 0)
        {
            int passo = (seq - _ultimo) & 0xFFFF;
            if (passo is 0 or >= 0x8000) { _estragado = true; return null; } // atrasado ou repetido
            if (passo != 1) { _estragado = true; _fragmento.Clear(); }
            MaiorSequencia += (uint)passo;
        }
        else MaiorSequencia = (uint)seq;
        _ultimo = seq;

        Desempacotar(d);
        if (!ultimoDoQuadro) return null;

        QuadroVideo? pronto = null;
        // Marca o começo do próximo quadro: sem ela o decodificador segura este até chegar outro,
        // e com a tela parada a última mudança não apareceria.
        _quadro.AddRange(FimDeQuadro);
        if (_estragado) { Descartados++; _esperaChave = true; }
        else if (_quadro.Count > FimDeQuadro.Length && (_chave || !_esperaChave)) { _esperaChave = false; pronto = new([.. _quadro], _chave); }
        pedirChave = _esperaChave;
        _quadro.Clear();
        _fragmento.Clear();
        _chave = _estragado = false;
        return pronto;
    }

    private void Desempacotar(ReadOnlySpan<byte> d)
    {
        if (d.Length < 3) return;
        switch (d[0] >> 1 & 0x3F)
        {
            case 48: // várias unidades no mesmo pacote
                for (d = d[2..]; d.Length >= 2;)
                {
                    int n = BinaryPrimitives.ReadUInt16BigEndian(d);
                    if (n > d.Length - 2) { _estragado = true; return; }
                    Unidade(d.Slice(2, n));
                    d = d[(2 + n)..];
                }
                break;
            case 49: // unidade partida em vários pacotes
                if ((d[2] & 0x80) != 0)
                {
                    _fragmento.Clear();
                    _fragmento.Add((byte)(d[0] & 0x81 | (d[2] & 0x3F) << 1));
                    _fragmento.Add(d[1]);
                }
                else if (_fragmento.Count == 0) { _estragado = true; return; }
                _fragmento.AddRange(d[3..]);
                if ((d[2] & 0x40) != 0)
                {
                    Unidade(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_fragmento));
                    _fragmento.Clear();
                }
                break;
            default: Unidade(d); break;
        }
    }

    private void Unidade(ReadOnlySpan<byte> u)
    {
        if (u.EndsWith(Rodape)) u = u[..^Rodape.Length];
        if (u.Length < 2) return;
        if ((u[0] >> 1 & 0x3F) is 19 or 20 or 21) _chave = true;
        _quadro.AddRange(Separador);
        _quadro.AddRange(u);
    }
}

internal static class Rtcp
{
    /// <summary>Aviso periódico de que estamos recebendo; sem ele o iPhone para a transmissão.</summary>
    public static byte[] Relatorio(uint nosso, uint dele, uint maior)
    {
        var b = new byte[44];
        b[0] = 0x81; b[1] = 201; b[3] = 7;
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4), nosso);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), dele);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), maior);
        b[32] = 0x81; b[33] = 202; b[35] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(36), nosso);
        b[40] = 1;
        return b;
    }

    /// <summary>Pede um quadro completo novo depois de uma perda.</summary>
    public static byte[] PedirChave(uint nosso, uint dele)
    {
        var b = new byte[12];
        b[0] = 0x81; b[1] = 206; b[3] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4), nosso);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), dele);
        return b;
    }
}
