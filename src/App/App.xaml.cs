using System.Windows;

namespace Janela;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        if (args is [.. var antes, "--lang", var lingua]) { Nucleo.Idioma.Forcar(lingua); args = antes; } // para ver o programa em outro idioma: --lang en
        string? raiz = null;
        if (args is [.. var resto, Instalacao.Raiz, var pasta]) (raiz, args) = (pasta, resto);
        if (args is [Instalacao.Remover] || Instalacao.EhInstalador) { new JanelaSetup(new Instalacao(raiz), args is [Instalacao.Remover]).Show(); return; }
        new MainWindow().Show();
    }
}
