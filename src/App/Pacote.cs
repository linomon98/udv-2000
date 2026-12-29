using static Nucleo.Idioma;
using System.IO;
using System.IO.Compression;

namespace Janela;

/// <summary>
/// O instalador é o programa seguido de um zip com os arquivos que vão junto (o UDV Espelho, o código dele e as licenças),
/// do tamanho do zip e de uma marca. Quem monta é o montar.ps1. A cópia instalada fica só com o programa.
/// </summary>
internal static class Pacote
{
    private const int Fim = 1 << 16; // uma assinatura digital pode vir depois da marca

    private static (long Inicio, long Tamanho)? Achar(FileStream f)
    {
        var fim = new byte[Math.Min(Fim, f.Length)];
        f.Position = f.Length - fim.Length;
        f.ReadExactly(fim);
        int m = fim.AsSpan().LastIndexOf("UDV2000-PACOTE-1"u8);
        if (m < 8) return null;
        long tam = BitConverter.ToInt64(fim, m - 8), inicio = f.Length - fim.Length + m - 8 - tam;
        if (tam < 22 || inicio <= 0) return null;
        f.Position = inicio;
        var pk = new byte[4];
        f.ReadExactly(pk);
        return pk.AsSpan().SequenceEqual("PK\u0003\u0004"u8) ? (inicio, tam) : null;
    }

    /// <summary>Grava só o programa em <paramref name="programa"/> e os outros arquivos em <paramref name="pasta"/>.</summary>
    public static void Abrir(string instalador, string programa, string pasta)
    {
        using var f = File.OpenRead(instalador);
        var (inicio, tam) = Achar(f) ?? throw new IOException(T("O instalador está incompleto. Baixe-o de novo.", "The installer is incomplete. Download it again."));
        using (var zip = new ZipArchive(new Trecho(f, inicio, tam)))
            zip.ExtractToDirectory(pasta, true);
        f.Position = 0;
        using var s = File.Create(programa);
        var b = new byte[1 << 20];
        for (long falta = inicio; falta > 0;)
        {
            int n = f.Read(b, 0, (int)Math.Min(b.Length, falta));
            if (n == 0) throw new EndOfStreamException();
            s.Write(b, 0, n);
            falta -= n;
        }
    }

    /// <summary>Um pedaço do arquivo visto como se fosse um arquivo inteiro.</summary>
    private sealed class Trecho(FileStream f, long inicio, long tam) : Stream
    {
        private long _p;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => tam;
        public override long Position { get => _p; set => _p = value; }
        public override int Read(byte[] b, int o, int n) => Read(b.AsSpan(o, n));
        public override int Read(Span<byte> b)
        {
            f.Position = inicio + _p;
            int n = f.Read(b[..(int)Math.Min(b.Length, Math.Max(0, tam - _p))]);
            _p += n;
            return n;
        }
        public override long Seek(long d, SeekOrigin o) => _p = o switch { SeekOrigin.Begin => d, SeekOrigin.Current => _p + d, _ => tam + d };
        public override void Flush() { }
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
    }
}
