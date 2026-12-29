using static Nucleo.Idioma;
using System.IO;
using System.Windows;
using Nucleo.AirPlay;
using Nucleo.Espelho;

namespace Janela;

/// <summary>
/// UDV Espelho: mostra no PC a tela do iPhone. Programa independente, sob a GPL-3.0; veja LICENSE.
/// Opções: --lang pt|en, --permitir-rede e --remover-rede (como administrador), --rede-liberada (sai com 0 se já está liberado).
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        if (args is [.. var antes, "--lang", var lingua]) { Forcar(lingua); args = antes; }
        if (args is [PermissaoRede.Argumento]) { Shutdown(PermissaoRede.Criar()); return; }
        if (args is ["--remover-rede"]) { Shutdown(PermissaoRede.Remover()); return; }
        if (args is ["--rede-liberada"]) { Shutdown(PermissaoRede.Liberada() ? 0 : 1); return; }
#if DEBUG
#pragma warning disable CA1416 // só para teste, neste Windows
        // Sem iPhone: --espelho-simulado <porta de simuladores/iphone_simulado.py>
        if (args is ["--espelho-simulado", var porta])
        {
            Mostrar(async ct =>
            {
                var tcp = new System.Net.Sockets.TcpClient { NoDelay = true };
                await tcp.ConnectAsync("127.0.0.1", int.Parse(porta), ct);
                return await SessaoEspelho.AbrirAsync(tcp.GetStream(), tcp, ct);
            });
            return;
        }
        if (args is [] && Environment.GetEnvironmentVariable("AIRPLAY_SIMULADO") is { } onde) args = ["--airplay-simulado", onde];
        // Sem iPhone: --airplay-simulado <arquivo onde escrever a porta>, com simuladores/iphone_airplay_simulado.py
        if (args is ["--airplay-simulado", var arquivo])
        {
            Mostrar(_ =>
            {
                var r = new ReceptorAirPlay(soLocal: true);
                File.WriteAllText(arquivo, r.Porta.ToString());
                return Task.FromResult<IFonteVideo>(r);
            });
            return;
        }
        static void Mostrar(Func<CancellationToken, Task<IFonteVideo>> abrir) => new JanelaEspelho(abrir) { ShowActivated = false }.Show();
#pragma warning restore CA1416
#endif
        new JanelaEspelho(_ => Task.FromResult<IFonteVideo>(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)
            ? new ReceptorAirPlay(registro: Path.Combine(AppContext.BaseDirectory, "retorno.log"))
            : throw new ErroEspelho(T("O retorno ao vivo precisa do Windows 10 versão 1903 ou mais novo.", "Screen mirroring needs Windows 10 version 1903 or later."))), usaRede: true).Show();
    }
}
