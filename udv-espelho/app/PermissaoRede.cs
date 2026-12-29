using static Nucleo.Idioma;
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace Janela;

/// <summary>
/// O firewall do Windows barra quem tenta falar com este programa até existir uma permissão. Sem ela o iPhone vê o PC,
/// mas fica preso em "conectando". Só lê as regras; criar a permissão passa pela pergunta de administrador do Windows.
/// </summary>
internal static class PermissaoRede
{
    public const string Argumento = "--permitir-rede";
    private static string Programa => Environment.ProcessPath!;

    public static bool Liberada()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules");
            if (k == null) return true;
            bool liberada = false;
            foreach (var nome in k.GetValueNames())
            {
                var partes = (k.GetValue(nome) as string ?? "").Split('|');
                if (!partes.Contains("Active=TRUE") || !partes.Contains("Dir=In")) continue;
                var app = partes.FirstOrDefault(p => p.StartsWith("App="))?[4..];
                if (app == null || !Environment.ExpandEnvironmentVariables(app).Equals(Programa, StringComparison.OrdinalIgnoreCase)) continue;
                if (partes.Contains("Action=Block")) return false; // o bloqueio vale mais que a permissão
                liberada |= partes.Contains("Action=Allow");
            }
            return liberada;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return true; }
    }

    /// <summary>Abre a pergunta de administrador do Windows. Falso se a pessoa recusar ou se não der certo.</summary>
    public static async Task<bool> PedirAsync()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Programa, Argumento) { UseShellExecute = true, Verb = "runas" })!;
            await p.WaitForExitAsync();
            return p.ExitCode == 0 && Liberada();
        }
        catch (Win32Exception) { return false; }
    }

    /// <summary>Roda já como administrador. Mexe só nas regras deste programa e aceita só aparelhos da mesma rede.</summary>
    public static int Criar()
    {
        Netsh("delete", "rule", "name=all", "dir=in", $"program={Programa}"); // tira um bloqueio antigo; falha se não houver nenhum
        return Netsh("add", "rule", T("name=UDV 2000 (espelhamento do iPhone)", "name=UDV 2000 (iPhone screen mirroring)"), "dir=in", "action=allow", $"program={Programa}", "profile=any", "remoteip=localsubnet");
    }

    /// <summary>Roda já como administrador. Tira as regras deste programa.</summary>
    public static int Remover() => Netsh("delete", "rule", "name=all", "dir=in", $"program={Programa}");

    private static int Netsh(params string[] args)
    {
        using var p = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "netsh.exe"), ["advfirewall", "firewall", .. args]) { CreateNoWindow = true })!;
        p.WaitForExit();
        return p.ExitCode;
    }
}
