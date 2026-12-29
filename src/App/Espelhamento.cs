using static Nucleo.Idioma;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Janela;

/// <summary>
/// Abre o UDV Espelho, um programa separado, na pasta ao lado. Aqui ele só é aberto, trazido para a frente e fechado.
/// </summary>
internal static class Espelhamento
{
    public const string Pasta = "Espelhamento", Exe = "UDV-Espelho.exe";
    private static Process? _aberto;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint janela);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint janela, int modo);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint janela);

    /// <summary>Nulo se deu certo; senão, o que dizer à pessoa.</summary>
    public static string? Abrir()
    {
        if (_aberto is { HasExited: false })
        {
            _aberto.Refresh();
            if (IsIconic(_aberto.MainWindowHandle)) ShowWindow(_aberto.MainWindowHandle, 9);
            SetForegroundWindow(_aberto.MainWindowHandle);
            return null;
        }
        var pasta = Path.Combine(AppContext.BaseDirectory, Pasta);
        try { _aberto = Process.Start(new ProcessStartInfo(Path.Combine(pasta, Exe), ["--lang", Portugues ? "pt" : "en"]) { WorkingDirectory = pasta }); return null; }
        catch (Win32Exception) { return T("O programa do espelhamento não está neste PC. Instale o UDV 2000 de novo.", "The screen mirroring program is not on this PC. Install UDV 2000 again."); }
    }

    public static void Fechar() { if (_aberto is { HasExited: false }) { _aberto.Refresh(); _aberto.CloseMainWindow(); } }
}
