using static Nucleo.Idioma;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Nucleo;

namespace Janela;

/// <summary>Janela do instalador e do desinstalador.</summary>
public partial class JanelaSetup : Window
{
    private readonly Instalacao _i;
    private Func<Task>? _fazer;
    private Action _outro;
    private bool _ocupado;

    internal JanelaSetup(Instalacao i, bool remover)
    {
        InitializeComponent();
        (_i, _outro) = (i, Close);
        if (remover)
        {
            Mostrar(T("REMOVER O UDV 2000?", "REMOVE UDV 2000?"), T("Os vídeos e as fotos que você já copiou continuam no PC. O app Dispositivos Apple também fica.", "The videos and photos you already copied stay on this PC. The Apple Devices app stays too."),
                T("REMOVER", "REMOVE"), RemoverAsync, T("CANCELAR", "CANCEL"), Close);
            return;
        }
        Mostrar(T("INSTALAR NESTE PC", "INSTALL ON THIS PC"), T($"O programa vai para {i.Pasta}, com atalhos na área de trabalho e no menu Iniciar. Depois, o Windows vai perguntar se permite o espelhamento da tela do iPhone na sua rede: escolha Sim.", $"The program goes to {i.Pasta}, with shortcuts on the desktop and in the Start menu. Windows will then ask whether to allow iPhone screen mirroring on your network: choose Yes."),
            T("INSTALAR", "INSTALL"), InstalarAsync, T("CANCELAR", "CANCEL"), Close);
        PainelApple.Visibility = AppleInstalado() ? Visibility.Collapsed : Visibility.Visible;
    }

#if DEBUG
    // Testes: SEM_APPLE faz de conta que o app da Apple falta. "falha" imita a loja recusando; outro valor imita ela instalando.
    private static readonly string? SemApple = Environment.GetEnvironmentVariable("SEM_APPLE");
    private static bool _simulado;
    private static bool AppleInstalado() => SemApple == null ? SuporteApple.Instalado() : _simulado;
    private static async Task<bool> InstalarAppleAsync()
    {
        if (SemApple == null) throw new InvalidOperationException("Em testes a loja não é chamada.");
        await Task.Delay(3000);
        return _simulado = SemApple != "falha";
    }
#else
    private static bool AppleInstalado() => SuporteApple.Instalado();
    private static Task<bool> InstalarAppleAsync() => SuporteApple.InstalarAsync();
#endif

    private void Mostrar(string titulo, string texto, string? fazer, Func<Task>? acao, string? outro, Action aoOutro)
    {
        (TxtTitulo.Text, TxtTexto.Text, BtnFazer.Content, BtnOutro.Content, _fazer, _outro) = (titulo, texto, fazer, outro, acao, aoOutro);
        BtnFazer.Visibility = fazer == null ? Visibility.Collapsed : Visibility.Visible;
        BtnOutro.Visibility = outro == null ? Visibility.Collapsed : Visibility.Visible;
        Barra.Visibility = fazer == null && outro == null ? Visibility.Visible : Visibility.Collapsed;
        PainelApple.Visibility = Visibility.Collapsed;
    }

    private void Andamento(string titulo, string texto) => Mostrar(titulo, texto, null, null, null, Close);

    private async Task InstalarAsync()
    {
        bool apple = PainelApple.Visibility == Visibility.Visible && MarcaApple.IsChecked == true;
        Andamento(T("INSTALANDO…", "INSTALLING…"), T("Copiando o programa.", "Copying the program."));
        await Task.Run(_i.Instalar);
        Andamento(T("PREPARANDO O ESPELHAMENTO…", "SETTING UP SCREEN MIRRORING…"), T("Se o Windows perguntar, escolha Sim. É isso que deixa o iPhone mostrar a tela neste PC.", "If Windows asks, choose Yes. That is what lets your iPhone show its screen on this PC."));
        _semRede = !await _i.LiberarRedeAsync();
        if (apple)
        {
            Andamento(T("INSTALANDO…", "INSTALLING…"), T("O UDV 2000 já está no PC. Agora a Microsoft Store está baixando o Dispositivos Apple, e isso pode levar alguns minutos.", "UDV 2000 is on this PC. The Microsoft Store is now downloading Apple Devices, which can take a few minutes."));
            _ocupado = false; // o programa já está instalado: dá para fechar, e a loja termina sozinha
            await InstalarAppleAsync();
        }
        Terminar();
    }

    private bool _semRede;

    private void Terminar()
    {
        var rede = !_semRede ? "" : T("\n\nO espelhamento ficou sem a permissão do Windows. Para liberar depois, clique em Espelhar tela e em Permitir conexão do iPhone.", "\n\nScreen mirroring did not get permission from Windows. To allow it later, click Mirror screen, then Allow iPhone connection.");
        if (AppleInstalado())
            Mostrar(T("PRONTO", "ALL SET"), T("Abra o programa e conecte o iPhone pelo cabo. Na primeira vez o Windows pode levar um minuto para preparar o iPhone.", "Open the program and connect your iPhone with the cable. The first time, Windows may take a minute to get the iPhone ready.") + rede,
                T("ABRIR", "OPEN"), AbrirAsync, T("FECHAR", "CLOSE"), Close);
        else
            Mostrar(T("FALTA UM PASSO", "ONE STEP LEFT"), T("O UDV 2000 foi instalado, mas o Dispositivos Apple não. Sem ele o PC não enxerga o iPhone. Abra a Microsoft Store, clique em Instalar e depois volte aqui.", "UDV 2000 is installed, but Apple Devices is not. Without it, this PC cannot see the iPhone. Open the Microsoft Store, click Install, then come back here.") + rede,
                T("ABRIR A MICROSOFT STORE", "OPEN MICROSOFT STORE"), () => { SuporteApple.AbrirLoja(); return Task.CompletedTask; }, T("JÁ INSTALEI", "I INSTALLED IT"), Terminar);
    }

    private Task AbrirAsync() { _i.Abrir(); Close(); return Task.CompletedTask; }

    private async Task RemoverAsync()
    {
        Andamento(T("REMOVENDO…", "REMOVING…"), "");
        bool rede = await _i.RetirarRedeAsync();
        await Task.Run(_i.Desinstalar);
        Mostrar(T("REMOVIDO", "REMOVED"), T("O UDV 2000 saiu deste PC.", "UDV 2000 is no longer on this PC.") + (rede ? "" : T(" A permissão de rede do espelhamento ficou no firewall do Windows, sem uso.", " The unused screen mirroring permission is still in Windows Firewall.")), T("FECHAR", "CLOSE"), () => { Close(); return Task.CompletedTask; }, null, Close);
    }

    private async void Fazer(object s, RoutedEventArgs e)
    {
        if (_ocupado || _fazer is not { } acao) return;
        _ocupado = true;
        try { await acao(); }
        catch (Exception x) { _ocupado = false; Mostrar(T("NÃO DEU CERTO", "SOMETHING WENT WRONG"), x.Message, T("TENTAR DE NOVO", "TRY AGAIN"), acao, T("FECHAR", "CLOSE"), Close); }
        finally { _ocupado = false; }
    }

    private void Outro(object s, RoutedEventArgs e) => _outro();
    private void AoFechar(object? s, CancelEventArgs e) => e.Cancel = _ocupado && BtnFazer.Visibility != Visibility.Visible;
    private void VerLicencaApple(object s, RoutedEventArgs e) => Link("https://www.apple.com/legal/sla/");
    private void VerTermosLoja(object s, RoutedEventArgs e) => Link("https://aka.ms/microsoft-store-terms-of-transaction");
    private static void Link(string u) { using var _ = Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); }
}
