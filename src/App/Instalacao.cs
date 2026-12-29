using static Nucleo.Idioma;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Janela;

/// <summary>
/// O instalador é este mesmo programa com "Setup" no nome e um pacote no fim (veja <see cref="Pacote"/>): ele se copia para a
/// pasta do usuário, cria os atalhos e se registra em Aplicativos instalados. Só a permissão de rede do espelhamento pede
/// administrador. "raiz" (só para testes) põe tudo dentro de uma pasta e não mexe no firewall.
/// </summary>
internal sealed class Instalacao(string? raiz = null)
{
    public const string Nome = "Ultimate Dump Videos for iOS 2000", Exe = "UDV2000.exe", Remover = "--desinstalar", Raiz = "--raiz";

    private static string Da(Environment.SpecialFolder p) => Environment.GetFolderPath(p);
    public string Pasta { get; } = Path.Combine(raiz ?? Path.Combine(Da(Environment.SpecialFolder.LocalApplicationData), "Programs"), "UDV 2000");
    public string Programa => Path.Combine(Pasta, Exe);
    private string[] Atalhos => [.. new[] { raiz ?? Da(Environment.SpecialFolder.DesktopDirectory), raiz == null ? Da(Environment.SpecialFolder.Programs) : Path.Combine(raiz, "Menu") }.Select(p => Path.Combine(p, Nome + ".lnk"))];
    private string PastaEspelho => Path.Combine(Pasta, Espelhamento.Pasta);
    // Só o que o instalador pôs, para a desinstalação não apagar nada da pessoa.
    private static readonly string[] DoEspelho = [Espelhamento.Exe, "LICENSE.txt", "LEIA-ME.txt", "codigo-fonte.zip", "retorno.log"];
    private string Chave => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\UDV2000" + (raiz == null ? "" : "-teste");

    public static bool EhInstalador => Path.GetFileName(Environment.ProcessPath!).Contains("Setup", StringComparison.OrdinalIgnoreCase);

    public void Instalar()
    {
        Directory.CreateDirectory(Pasta);
        var novo = Programa + ".novo";
        try
        {
            Pacote.Abrir(Environment.ProcessPath!, novo, Pasta);
            File.Move(novo, Programa, true); // falha se a versão antiga estiver aberta, e ela continua inteira
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(novo);
            if (File.Exists(Programa)) throw new IOException(T("Feche o UDV 2000 e tente de novo.", "Close UDV 2000 and try again."), e);
            throw;
        }
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (var a in Atalhos)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(a)!);
            var l = sh.CreateShortcut(a);
            (l.TargetPath, l.WorkingDirectory, l.IconLocation) = (Programa, Pasta, Programa + ",0");
            l.Save();
        }
        using var k = Registry.CurrentUser.CreateSubKey(Chave);
        k.SetValue("DisplayName", Nome);
        k.SetValue("DisplayIcon", Programa);
        k.SetValue("DisplayVersion", typeof(Instalacao).Assembly.GetName().Version!.ToString(3));
        k.SetValue("Publisher", "UDV 2000");
        k.SetValue("InstallLocation", Pasta);
        k.SetValue("UninstallString", $"\"{Programa}\" {Remover}{(raiz == null ? "" : $" {Raiz} \"{raiz}\"")}");
        k.SetValue("EstimatedSize", (int)(new DirectoryInfo(Pasta).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024), RegistryValueKind.DWord);
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>O firewall do Windows já deixa o iPhone falar com o espelhamento.</summary>
    public Task<bool> RedeLiberadaAsync() => RedeAsync("--rede-liberada", false);

    /// <summary>Deixa o PC pronto para espelhar. O Windows pede a permissão de administrador; falso se a pessoa recusar.</summary>
    public async Task<bool> LiberarRedeAsync() => await RedeLiberadaAsync() || (await RedeAsync("--permitir-rede", true) && await RedeLiberadaAsync());

    /// <summary>Desfaz <see cref="LiberarRedeAsync"/>. Não pede administrador se não houver nada a tirar.</summary>
    public async Task<bool> RetirarRedeAsync() => !File.Exists(Path.Combine(PastaEspelho, Espelhamento.Exe)) || !await RedeLiberadaAsync() || await RedeAsync("--remover-rede", true);

    private async Task<bool> RedeAsync(string pedido, bool administrador)
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("REDE_TESTE") is { } r) // "ok" ou "recusa": imita a resposta da pessoa ao Windows
        {
            await Task.Delay(500);
            if (administrador && r == "ok") _redeSimulada = pedido == "--permitir-rede";
            return administrador ? r == "ok" : _redeSimulada;
        }
#endif
        if (raiz != null) return true; // testes não mexem no firewall
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(PastaEspelho, Espelhamento.Exe), [pedido, "--lang", Portugues ? "pt" : "en"]) { UseShellExecute = administrador, Verb = administrador ? "runas" : "" })!;
            await p.WaitForExitAsync();
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; } // a pessoa escolheu Não
    }
#if DEBUG
    private static bool _redeSimulada = Environment.GetEnvironmentVariable("REDE_TESTE_JA") != null;
#endif

    /// <summary>Tira só o que o instalador pôs. Os vídeos copiados e o app da Apple ficam. Feche o programa logo depois.</summary>
    public void Desinstalar()
    {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (var a in Atalhos)
            if (File.Exists(a) && string.Equals((string)sh.CreateShortcut(a).TargetPath, Programa, StringComparison.OrdinalIgnoreCase)) File.Delete(a);
        Registry.CurrentUser.DeleteSubKeyTree(Chave, false);
        foreach (var n in DoEspelho) File.Delete(Path.Combine(PastaEspelho, n));
        if (Directory.Exists(PastaEspelho) && !Directory.EnumerateFileSystemEntries(PastaEspelho).Any()) Directory.Delete(PastaEspelho);
        File.Delete(Path.Combine(Pasta, "LICENCAS.txt"));
        File.Delete(Path.Combine(Pasta, "retorno.log")); // de versões antigas
        // O Windows não deixa um programa aberto se apagar: o cmd tenta a cada segundo, por até 15 minutos, até ele fechar. O rmdir só tira a pasta se ficou vazia.
        using var _ = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c \"for /l %i in (1,1,900) do @(del /q \"{Programa}\" 2>nul & if exist \"{Programa}\" (ping -n 2 127.0.0.1 >nul) else (rmdir \"{Pasta}\" & exit))\"") { CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
    }

    public void Abrir() { using var _ = Process.Start(new ProcessStartInfo(Programa) { UseShellExecute = true, WorkingDirectory = Pasta }); }
}
