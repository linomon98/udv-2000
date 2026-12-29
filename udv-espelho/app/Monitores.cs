using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Janela;

internal static class Monitores
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Info { public int Tamanho; public Lados Monitor, Area; public uint Marcas; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Lados { public int Esquerda, Topo, Direita, Base; }

    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint janela, uint senao);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref Info info);

    /// <summary>Encolhe a janela, e o mínimo dela, para caber em telas menores ou com zoom do Windows. Chame antes de mostrar.</summary>
    public static void Caber(Window w)
    {
        var a = SystemParameters.WorkArea;
#if DEBUG
        if (Environment.GetEnvironmentVariable("TELA_TESTE") is { } m) a = Rect.Parse("0,0," + m); // finge uma tela menor: TELA_TESTE=1366,728
#endif
        (w.MinWidth, w.MinHeight) = (Math.Min(w.MinWidth, a.Width), Math.Min(w.MinHeight, a.Height));
        (w.Width, w.Height) = (Math.Min(w.Width, a.Width), Math.Min(w.Height, a.Height));
    }

    /// <summary>Área livre, sem a barra de tarefas, do monitor onde a janela está. SystemParameters.WorkArea é só a do monitor principal.</summary>
    public static Rect AreaDe(Window w)
    {
        var i = new Info { Tamanho = Marshal.SizeOf<Info>() };
        if (PresentationSource.FromVisual(w)?.CompositionTarget is not { } alvo
            || !GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(w).Handle, 2 /* o mais próximo */), ref i)) return SystemParameters.WorkArea;
        Matrix m = alvo.TransformFromDevice;
        return new Rect(m.Transform(new Point(i.Area.Esquerda, i.Area.Topo)), m.Transform(new Point(i.Area.Direita, i.Area.Base)));
    }
}
