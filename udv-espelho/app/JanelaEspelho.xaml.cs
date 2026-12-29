using static Nucleo.Idioma;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nucleo.Espelho;

namespace Janela;

/// <summary>Mostra a tela do iPhone. Decodifica em uma thread própria e pinta só a imagem mais nova.</summary>
public partial class JanelaEspelho : Window
{
    private readonly Func<CancellationToken, Task<IFonteVideo>> _abrir;
    private readonly object _troca = new();
    private Imagem _pronta = new(), _naTela = new();
    private bool _temNova, _agendada, _rodando, _podeFechar;
    private CancellationTokenSource _fim = new();
    private Task _trabalho = Task.CompletedTask;
    private WriteableBitmap? _bitmap;
    private int _imagens;

    public JanelaEspelho(Func<CancellationToken, Task<IFonteVideo>> abrir, bool usaRede = false)
    {
        InitializeComponent();
        Monitores.Caber(this);
        if (usaRede && !PermissaoRede.Liberada()) PainelRede.Visibility = Visibility.Visible;
        _abrir = abrir;
        Loaded += (_, _) => Comecar();
    }

    private void Comecar()
    {
        if (_rodando) return;
        _rodando = true;
        _fim = new();
        Avisar(T("Preparando…", "Getting ready…"), false);
        _trabalho = RodarAsync(_fim.Token);
    }

    private void Avisar(string? texto, bool repetir)
    {
        Aviso.Visibility = texto == null ? Visibility.Collapsed : Visibility.Visible;
        BtnDeNovo.Visibility = repetir ? Visibility.Visible : Visibility.Collapsed;
        if (texto != null) { TxtAviso.Text = texto; Tela.Source = _bitmap = null; TxtEstado.Text = T("AGUARDANDO", "WAITING"); }
    }

    private async Task RodarAsync(CancellationToken ct)
    {
        string? erro = null;
        try
        {
            await using var s = await Task.Run(() => _abrir(ct), ct);
            var fio = new TaskCompletionSource();
            new Thread(() =>
            {
                try { Decodificar(s, ct); fio.SetResult(); }
                catch (Exception e) { fio.SetException(e); }
            }) { IsBackground = true, Name = "Decodificador" }.Start();
            var relogio = Stopwatch.StartNew();
            string? aviso = null;
            while (await Task.WhenAny(fio.Task, Task.Delay(250, CancellationToken.None)) != fio.Task)
            {
                if (s.Aviso != aviso && (aviso = s.Aviso) != null) Avisar(aviso, false);
                if (relogio.ElapsedMilliseconds < 1000) continue;
                if (_bitmap != null) TxtEstado.Text = $"{_imagens / relogio.Elapsed.TotalSeconds:0} {T("IMAGENS/S", "FPS")}";
                _imagens = 0;
                relogio.Restart();
            }
            await fio.Task;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { erro = (e as ErroEspelho ?? e.InnerException as ErroEspelho)?.Message ?? T($"O espelhamento parou: {e.Message}", $"Mirroring stopped: {e.Message}"); }
        _rodando = false;
        if (!ct.IsCancellationRequested) Avisar(erro ?? T("O espelhamento terminou.", "Mirroring ended."), true);
    }

    private void Decodificar(IFonteVideo s, CancellationToken ct)
    {
        using var d = new Decodificador(s.H264);
        var livre = new Imagem();
        while (s.Quadros.WaitToReadAsync(ct).AsTask().GetAwaiter().GetResult())
            while (s.Quadros.TryRead(out var q))
            {
                // Se o PC atrasar, decodifica sem pintar até alcançar o iPhone.
                var alvo = s.Quadros.Count < 3 ? livre : null;
                if (!d.Decodificar(q.Dados, alvo) || alvo == null) continue;
                bool agendar;
                lock (_troca)
                {
                    (livre, _pronta) = (_pronta, livre);
                    _temNova = true;
                    agendar = !_agendada;
                    _agendada = true;
                }
                if (agendar) Dispatcher.BeginInvoke(Pintar, System.Windows.Threading.DispatcherPriority.Render);
            }
        ct.ThrowIfCancellationRequested();
    }

    private void Pintar()
    {
        lock (_troca)
        {
            _agendada = false;
            if (!_temNova) return;
            _temNova = false;
            (_pronta, _naTela) = (_naTela, _pronta);
        }
        if (!_rodando) return;
        var i = _naTela;
        if (_bitmap == null || _bitmap.PixelWidth != i.Largura || _bitmap.PixelHeight != i.Altura)
        {
            Tela.Source = _bitmap = new WriteableBitmap(i.Largura, i.Altura, 96, 96, PixelFormats.Bgr32, null);
            Avisar(null, false);
            // Vídeo deitado em janela em pé (ou o contrário): vira a janela junto.
            bool deitado = (i.Largura > i.Altura) ^ (Giro.Angle % 180 != 0);
            if (deitado != Width > Height) VirarJanela(deitado);
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, i.Largura, i.Altura), i.Bgra, i.Largura * 4, 0);
        _imagens++;
    }

    private async void PermitirRede(object s, RoutedEventArgs e)
    {
        BtnRede.IsEnabled = false;
        if (await PermissaoRede.PedirAsync()) PainelRede.Visibility = Visibility.Collapsed;
        else TxtRede.Text = T("A permissão não foi criada. Sem ela o iPhone fica preso em \"conectando\". Clique de novo e escolha Sim na pergunta do Windows.", "The permission was not created. Without it, the iPhone gets stuck on \"connecting\". Click again and choose Yes when Windows asks.");
        BtnRede.IsEnabled = true;
    }

    /// <summary>A licença e o código-fonte vêm na mesma pasta do programa.</summary>
    private void VerCodigo(object s, RoutedEventArgs e) { using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppContext.BaseDirectory.TrimEnd('\\')}\"")); }

    private void DeNovo(object s, RoutedEventArgs e) => Comecar();
    private void Girar(object s, RoutedEventArgs e)
    {
        Giro.Angle = (Giro.Angle + 90) % 360;
        VirarJanela(_bitmap == null ? Width < Height : (_bitmap.PixelWidth > _bitmap.PixelHeight) ^ (Giro.Angle % 180 != 0));
    }

    private void VirarJanela(bool deitado)
    {
        if (WindowState != WindowState.Normal) return;
        var area = Monitores.AreaDe(this);
        (Width, Height) = (Math.Min(deitado ? 1120 : 440, area.Width), Math.Min(deitado ? 680 : 960, area.Height));
        (Left, Top) = (Math.Clamp(Left, area.Left, area.Right - Width), Math.Clamp(Top, area.Top, area.Bottom - Height));
    }

    private void TelaCheia(object? s, RoutedEventArgs? e)
    {
        bool cheia = WindowStyle != WindowStyle.None;
        WindowState = WindowState.Normal; // sem isto a barra de tarefas continua por cima
        WindowStyle = cheia ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = cheia ? WindowState.Maximized : WindowState.Normal;
        Rodape.Visibility = Topo.Visibility = cheia ? Visibility.Collapsed : Visibility.Visible;
        Moldura.Margin = new Thickness(cheia ? 0 : 16, 0, cheia ? 0 : 16, 0);
        Moldura.Padding = new Thickness(cheia ? 0 : 10);
        Moldura.CornerRadius = new CornerRadius(cheia ? 0 : 24);
    }

    private void Tecla(object s, KeyEventArgs e)
    {
        if (e.Key == Key.F11 || (e.Key == Key.Escape && WindowStyle == WindowStyle.None)) TelaCheia(null, null);
    }

    private async void AoFechar(object? s, System.ComponentModel.CancelEventArgs e)
    {
        if (_podeFechar) return;
        // Espera avisar o iPhone que paramos.
        e.Cancel = true;
        Hide();
        _fim.Cancel();
        await Task.WhenAny(_trabalho, Task.Delay(5000));
        _podeFechar = true;
        _ = Dispatcher.BeginInvoke(Close);
    }
}
