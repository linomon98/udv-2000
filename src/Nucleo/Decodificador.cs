using static Nucleo.Idioma;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nucleo;

/// <summary>O Windows não conseguiu decodificar o vídeo; a mensagem diz por quê.</summary>
public sealed class ErroVideo(string mensagem) : Exception(mensagem);

/// <summary>Imagem pronta para a tela: 4 bytes por ponto (azul, verde, vermelho, livre).</summary>
public sealed class Imagem
{
    public byte[] Bgra = [];
    public int Largura, Altura;
}

/// <summary>
/// Usa os decodificadores HEVC e H.264 do próprio Windows (Media Foundation). Nada é instalado.
/// Todas as chamadas devem vir da mesma thread.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class Decodificador : IDisposable
{
    private const int MaisEntrada = unchecked((int)0xC00D6D72), MudouFormato = unchecked((int)0xC00D6D61), Cheio = unchecked((int)0xC00D36B5);
    private static readonly Guid Categoria = new("d6c02d4b-6833-45b4-971a-05a4b04bab91"), Video = new("73646976-0000-0010-8000-00AA00389B71"),
        Hevc = new("43564548-0000-0010-8000-00AA00389B71"), Avc = new("34363248-0000-0010-8000-00AA00389B71"), Nv12 = new("3231564E-0000-0010-8000-00AA00389B71"),
        TipoMaior = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtipo = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        Tamanho = new("1652c33d-d6b2-4012-b834-72030849a37d"), Passo = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
        Recorte = new("d7388766-18fe-48c6-a177-ee894867c8c4"), Faixa = new("c21b8ee5-b956-4071-8daf-325edf5cab11"),
        Matriz = new("3e23d450-2c75-4d25-a00e-b91670d12327"), BaixoAtraso = new("9c27891a-ed7a-40e1-88e8-b22727a024ee"),
        IidTransform = new("bf94c121-5b05-4e6f-8000-ba598961414d");

    [StructLayout(LayoutKind.Sequential)] private struct Registro { public Guid Maior, Sub; }
    [StructLayout(LayoutKind.Sequential)] private struct Saida { public uint Id; public nint Amostra; public uint Estado; public nint Eventos; }
    [StructLayout(LayoutKind.Sequential)] private struct InfoSaida { public uint Marcas, Tamanho, Alinhamento; }

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint versao, uint marcas);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out nint tipo);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out nint amostra);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(int n, out nint buffer);
    [DllImport("mfplat.dll")] private static extern int MFTEnumEx(Guid categoria, uint marcas, Registro* entrada, Registro* saida, out nint* ativadores, out uint n);

    private nint _mft;
    private int _largura, _altura, _passo, _linhas, _x, _y, _tamanhoSaida;
    private bool _faixaCheia, _bt601, _forneceAmostra;
    private long _tempo;

    // Métodos COM chamados pela posição na tabela da interface.
    private static nint F(nint o, int i) => (*(nint**)o)[i];
    private static void Ok(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    private static void Soltar(ref nint p) { if (p != 0) Marshal.Release(p); p = 0; }
    private static void PorGuid(nint a, Guid k, Guid v) => Ok(((delegate* unmanaged<nint, Guid*, Guid*, int>)F(a, 24))(a, &k, &v));
    private static void PorU64(nint a, Guid k, ulong v) => Ok(((delegate* unmanaged<nint, Guid*, ulong, int>)F(a, 22))(a, &k, v));
    private static int PorU32(nint a, Guid k, uint v) => ((delegate* unmanaged<nint, Guid*, uint, int>)F(a, 21))(a, &k, v);
    private static uint? U32(nint a, Guid k) { uint v; return ((delegate* unmanaged<nint, Guid*, uint*, int>)F(a, 7))(a, &k, &v) >= 0 ? v : null; }
    private static ulong? U64(nint a, Guid k) { ulong v; return ((delegate* unmanaged<nint, Guid*, ulong*, int>)F(a, 8))(a, &k, &v) >= 0 ? v : null; }
    private void Mensagem(uint m) => ((delegate* unmanaged<nint, uint, nint, int>)F(_mft, 23))(_mft, m, 0);

    public Decodificador(bool h264 = false)
    {
        try { Ok(MFStartup(0x00020070, 1)); }
        catch (DllNotFoundException) { throw new ErroVideo(T("Este Windows (edição N) veio sem os recursos de vídeo. Em Configurações, procure Recursos opcionais e adicione o Media Feature Pack.", "This edition of Windows (N) came without video features. In Settings, search for Optional features and add the Media Feature Pack.")); }
        try { Abrir(h264 ? Avc : Hevc, h264 ? (1920u, 1080u) : (1264u, 2736u)); }
        catch { Dispose(); throw; }
    }

    private void Abrir(Guid formato, (uint L, uint A) palpite)
    {
        var entrada = new Registro { Maior = Video, Sub = formato };
        Ok(MFTEnumEx(Categoria, 0x1 | 0x10 | 0x40, &entrada, null, out var lista, out uint n)); // síncronos, locais, em ordem de preferência
        try
        {
            for (uint i = 0; i < n && _mft == 0; i++)
            {
                var iid = IidTransform;
                nint t;
                if (((delegate* unmanaged<nint, Guid*, nint*, int>)F(lista[i], 33))(lista[i], &iid, &t) >= 0) _mft = t;
            }
        }
        finally
        {
            for (uint i = 0; i < n; i++) Marshal.Release(lista[i]);
            Marshal.FreeCoTaskMem((nint)lista);
        }
        if (_mft == 0) throw new ErroVideo(formato == Avc ? T("Este Windows não tem o decodificador de vídeo H.264 da Microsoft.", "This PC does not have the Microsoft H.264 video decoder.") : T("Este Windows não tem o decodificador de vídeo HEVC da Microsoft (Extensões de Vídeo HEVC, na Microsoft Store).", "This PC does not have the Microsoft HEVC video decoder (HEVC Video Extensions, in the Microsoft Store)."));

        nint atributos;
        if (((delegate* unmanaged<nint, nint*, int>)F(_mft, 8))(_mft, &atributos) >= 0)
        {
            _ = PorU32(atributos, BaixoAtraso, 1);
            Soltar(ref atributos);
        }
        Ok(MFCreateMediaType(out var tipo));
        try
        {
            PorGuid(tipo, TipoMaior, Video);
            PorGuid(tipo, Subtipo, formato);
            PorU64(tipo, Tamanho, (ulong)palpite.L << 32 | palpite.A); // só um palpite; o tamanho certo vem do vídeo
            Ok(((delegate* unmanaged<nint, uint, nint, uint, int>)F(_mft, 15))(_mft, 0, tipo, 0));
        }
        finally { Soltar(ref tipo); }
        EscolherSaida();
        Mensagem(0x10000000); // vai começar
        Mensagem(0x10000003); // início do vídeo
    }

    private void EscolherSaida()
    {
        for (uint i = 0; ; i++)
        {
            nint t;
            Ok(((delegate* unmanaged<nint, uint, uint, nint*, int>)F(_mft, 14))(_mft, 0, i, &t));
            try
            {
                Guid sub, k = Subtipo;
                if (((delegate* unmanaged<nint, Guid*, Guid*, int>)F(t, 10))(t, &k, &sub) < 0 || sub != Nv12) continue;
                Ok(((delegate* unmanaged<nint, uint, nint, uint, int>)F(_mft, 16))(_mft, 0, t, 0));
                var tam = U64(t, Tamanho) ?? 0;
                (_largura, _linhas) = ((int)(tam >> 32), (int)(uint)tam);
                _altura = _linhas;
                _passo = (int)(U32(t, Passo) ?? (uint)_largura);
                if (_passo < _largura) _passo = _largura;
                (_x, _y) = (0, 0);
                var area = stackalloc byte[16];
                uint lido;
                var r = Recorte;
                if (((delegate* unmanaged<nint, Guid*, byte*, uint, uint*, int>)F(t, 15))(t, &r, area, 16, &lido) >= 0 && lido == 16)
                {
                    var a = new ReadOnlySpan<byte>(area, 16);
                    int x = BinaryPrimitives.ReadInt16LittleEndian(a[2..]), y = BinaryPrimitives.ReadInt16LittleEndian(a[6..]);
                    int l = BinaryPrimitives.ReadInt32LittleEndian(a[8..]), h = BinaryPrimitives.ReadInt32LittleEndian(a[12..]);
                    if (l > 0 && h > 0 && x >= 0 && y >= 0 && x + l <= _largura && y + h <= _linhas) (_x, _y, _largura, _altura) = (x, y, l, h);
                }
                _faixaCheia = U32(t, Faixa) is not 2;
                _bt601 = U32(t, Matriz) is 2;
                InfoSaida info;
                Ok(((delegate* unmanaged<nint, uint, InfoSaida*, int>)F(_mft, 7))(_mft, 0, &info));
                _forneceAmostra = (info.Marcas & 0x100) != 0;
                _tamanhoSaida = Math.Max((int)info.Tamanho, _passo * _linhas * 3 / 2);
                return;
            }
            finally { Soltar(ref t); }
        }
    }

    /// <summary>Decodifica um quadro e entrega em <paramref name="destino"/> a imagem mais nova. Sem destino, só mantém o vídeo em dia.</summary>
    public bool Decodificar(byte[] dados, Imagem? destino)
    {
        nint amostra = 0;
        bool saiu = false;
        try
        {
            amostra = NovaAmostra(dados.Length);
            Escrever(amostra, dados);
            Ok(((delegate* unmanaged<nint, long, int>)F(amostra, 36))(amostra, _tempo));
            _tempo += 166_667;
            for (int tentativa = 0; ; tentativa++)
            {
                int hr = ((delegate* unmanaged<nint, uint, nint, uint, int>)F(_mft, 24))(_mft, 0, amostra, 0);
                if (hr != Cheio || tentativa > 2) { Ok(hr); break; }
                saiu |= Retirar(destino);
            }
            return saiu | Retirar(destino);
        }
        finally { Soltar(ref amostra); }
    }

    /// <summary>Decodifica um quadro sozinho, sem esperar os próximos. Depois disto, descarte o decodificador.</summary>
    public bool DecodificarUnico(byte[] dados, Imagem destino)
    {
        if (Decodificar(dados, destino)) return true;
        Mensagem(1); // não vem mais nada: entregue o que tem
        return Retirar(destino);
    }

    private bool Retirar(Imagem? destino)
    {
        bool saiu = false;
        nint ultima = 0;
        try
        {
            while (true)
            {
                var s = new Saida { Amostra = _forneceAmostra ? 0 : NovaAmostra(_tamanhoSaida) };
                uint estado;
                int hr = ((delegate* unmanaged<nint, uint, uint, Saida*, uint*, int>)F(_mft, 25))(_mft, 0, 1, &s, &estado);
                Soltar(ref s.Eventos);
                if (hr >= 0 && s.Amostra != 0)
                {
                    Soltar(ref ultima);
                    ultima = s.Amostra;
                    saiu = true;
                    continue;
                }
                Soltar(ref s.Amostra);
                if (hr == MudouFormato)
                {
                    if (ultima != 0) { if (destino != null) Converter(ultima, destino); Soltar(ref ultima); }
                    EscolherSaida();
                    continue;
                }
                if (hr < 0 && hr != MaisEntrada) Ok(hr);
                break;
            }
            if (ultima != 0 && destino != null) Converter(ultima, destino);
            return saiu;
        }
        finally { Soltar(ref ultima); }
    }

    private static nint NovaAmostra(int n)
    {
        Ok(MFCreateSample(out var a));
        nint b = 0;
        try
        {
            Ok(MFCreateMemoryBuffer(n, out b));
            Ok(((delegate* unmanaged<nint, nint, int>)F(a, 42))(a, b));
            return a;
        }
        catch { Soltar(ref a); throw; }
        finally { Soltar(ref b); }
    }

    private static void Escrever(nint amostra, byte[] d)
    {
        nint b;
        Ok(((delegate* unmanaged<nint, uint, nint*, int>)F(amostra, 40))(amostra, 0, &b));
        try
        {
            byte* p; uint max, atual;
            Ok(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)F(b, 3))(b, &p, &max, &atual));
            d.CopyTo(new Span<byte>(p, d.Length));
            Ok(((delegate* unmanaged<nint, int>)F(b, 4))(b));
            Ok(((delegate* unmanaged<nint, uint, int>)F(b, 6))(b, (uint)d.Length));
        }
        finally { Soltar(ref b); }
    }

    private void Converter(nint amostra, Imagem destino)
    {
        nint b;
        Ok(((delegate* unmanaged<nint, nint*, int>)F(amostra, 41))(amostra, &b));
        try
        {
            byte* p; uint max, atual;
            Ok(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)F(b, 3))(b, &p, &max, &atual));
            try
            {
                if (atual < (uint)(_passo * _linhas * 3 / 2)) throw new InvalidDataException(T("Imagem incompleta do decodificador.", "The decoder returned an incomplete picture."));
                Pintar(p, destino);
            }
            finally { ((delegate* unmanaged<nint, int>)F(b, 4))(b); }
        }
        finally { Soltar(ref b); }
    }

    internal static double MsConverter;

    private void Pintar(byte* nv12, Imagem destino)
    {
        var inicio = System.Diagnostics.Stopwatch.GetTimestamp();
        int l = _largura, h = _altura, passo = _passo, x0 = _x, y0 = _y;
        if (destino.Bgra.Length != l * h * 4) destino.Bgra = new byte[l * h * 4];
        (destino.Largura, destino.Altura) = (l, h);
        // Coeficientes em ponto fixo (16 bits) para as duas matrizes e as duas faixas de brilho.
        double kr = _bt601 ? 0.299 : 0.2126, kb = _bt601 ? 0.114 : 0.0722, kg = 1 - kr - kb, ec = _faixaCheia ? 1 : 255.0 / 224;
        int ey = (int)((_faixaCheia ? 1 : 255.0 / 219) * 65536), dy = _faixaCheia ? 0 : 16;
        int rv = (int)(2 * (1 - kr) * ec * 65536), bu = (int)(2 * (1 - kb) * ec * 65536);
        int gu = (int)(2 * kb * (1 - kb) / kg * ec * 65536), gv = (int)(2 * kr * (1 - kr) / kg * ec * 65536);
        nint baseY = (nint)(nv12 + y0 * passo + x0), baseC = (nint)(nv12 + _linhas * passo + y0 / 2 * passo + (x0 & ~1));
        fixed (byte* s = destino.Bgra)
        {
            nint saida = (nint)s;
            Parallel.For(0, (h + 15) / 16, faixa =>
            {
                for (int y = faixa * 16, fim = Math.Min(h, y + 16); y < fim; y++)
                {
                    byte* py = (byte*)baseY + y * passo, pc = (byte*)baseC + y / 2 * passo;
                    uint* o = (uint*)saida + y * l;
                    for (int x = 0; x < l; x++)
                    {
                        int c = (py[x] - dy) * ey + 32768, u = pc[x & ~1] - 128, v = pc[x | 1] - 128;
                        o[x] = 0xFF000000 | Byte(c + rv * v) << 16 | Byte(c - gu * u - gv * v) << 8 | Byte(c + bu * u);
                    }
                }
            });
        }
        MsConverter += System.Diagnostics.Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;

        static uint Byte(int v) => (uint)(v < 0 ? 0 : v > 0xFFFFFF ? 255 : v >> 16);
    }

    public void Dispose()
    {
        Soltar(ref _mft);
        _ = MFShutdown();
    }
}
