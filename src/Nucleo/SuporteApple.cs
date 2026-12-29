using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Nucleo;

/// <summary>
/// O programa só usa da Apple o serviço USB (porta local 27015), que vem no app Dispositivos Apple ou no iTunes.
/// O driver do cabo é entregue pelo próprio Windows. A licença da Apple proíbe redistribuir o app, então
/// aqui ele só é procurado, aberto ou pedido à Microsoft Store, nunca levado junto.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SuporteApple
{
    private const string Produto = "9NP83LWLPZ9K"; // Dispositivos Apple na Microsoft Store
    private static readonly string[] Apps = ["AppleInc.AppleDevices", "AppleInc.iTunes"];
    private const string Pacotes = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    public static async Task<bool> EstaAtivoAsync()
    {
        try
        {
            using var c = new TcpClient();
            using var limite = new CancellationTokenSource(1000);
            await c.ConnectAsync("127.0.0.1", 27015, limite.Token);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { return false; }
    }

    private static string? AppDaLoja()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Pacotes);
        var nomes = k?.GetSubKeyNames() ?? [];
        return Apps.FirstOrDefault(a => nomes.Any(n => n.StartsWith(a + "_", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Há um app da Apple com o serviço USB: da Microsoft Store, ou o iTunes antigo.</summary>
    public static bool Instalado()
    {
        if (AppDaLoja() != null) return true;
        using var servico = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Apple Mobile Device Service");
        return servico != null;
    }

    /// <summary>Abre o app da Apple se preciso e espera o serviço subir.</summary>
    public static async Task<bool> GarantirAsync(CancellationToken ct = default)
    {
        if (await EstaAtivoAsync()) return true;
        if (AppDaLoja() is { } app)
            try { using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $@"shell:AppsFolder\{app}_nzyj5cx40ttqa!{(app == Apps[0] ? "App" : "iTunes")}") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { return false; }
        else if (!Instalado()) return false;
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(500, ct);
            if (await EstaAtivoAsync()) return true;
        }
        return false;
    }

    /// <summary>Pede o Dispositivos Apple à Microsoft Store pelo winget do Windows. Só chame depois de a pessoa aceitar as licenças.</summary>
    public static async Task<bool> InstalarAsync(CancellationToken ct = default)
    {
        try
        {
            var i = new ProcessStartInfo("winget", ["install", "--id", Produto, "--source", "msstore", "--silent",
                "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"]) { CreateNoWindow = true };
            using var p = Process.Start(i)!;
            await p.WaitForExitAsync(ct);
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // Windows sem winget
        for (int i = 0; i < 20 && !Instalado(); i++) await Task.Delay(500, ct);
        return Instalado();
    }

    /// <summary>Abre a página do app na Microsoft Store, para instalar à mão.</summary>
    public static void AbrirLoja()
    {
        try { using var _ = Process.Start(new ProcessStartInfo("ms-windows-store://pdp/?ProductId=" + Produto) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { using var _ = Process.Start(new ProcessStartInfo("https://apps.microsoft.com/detail/" + Produto) { UseShellExecute = true }); }
    }
}
