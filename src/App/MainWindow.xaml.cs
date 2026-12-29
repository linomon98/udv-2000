using static Nucleo.Idioma;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Nucleo;

namespace Janela;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _relogio = new() { Interval = TimeSpan.FromSeconds(2) };
    private ClienteIPhone? _iphone;
    private List<ItemVideo> _itens = [];
    private CancellationTokenSource? _copia;
    private bool _ocupado;
    private string? _recusado;
    private string _pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "iPhone");

    public MainWindow()
    {
        InitializeComponent();
        Monitores.Caber(this);
#if DEBUG
        if (Environment.GetEnvironmentVariable("PASTA_TESTE") is { } teste) _pasta = teste; // testes não gravam na pasta da pessoa
#endif
        TxtPasta.Text = _pasta;
        _relogio.Tick += async (_, _) => await VerificarAsync();
        Loaded += async (_, _) => { await VerificarAsync(); _relogio.Start(); };
    }

    /// <summary>Em janela pequena, tudo encolhe por igual, para a lista continuar com espaço.</summary>
    private void Encolher(object s, SizeChangedEventArgs e) =>
        Escala.ScaleX = Escala.ScaleY = Math.Min(1, Math.Min(ActualWidth / 1040, ActualHeight / 720));

    private async Task VerificarAsync()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("DEMO") is { } demo) { Demonstrar(demo); return; }
#endif
        if (_ocupado) return;
        _ocupado = true;
        try
        {
            if (!await SuporteApple.EstaAtivoAsync())
            {
                Desconectar(T("Iniciando o suporte da Apple…", "Starting Apple support…"), "");
                if (!await SuporteApple.GarantirAsync())
                {
                    Desconectar(T("Falta o suporte USB da Apple", "Apple USB support is missing"), T("Instale o app gratuito Dispositivos Apple pela Microsoft Store e abra este programa de novo.", "Install the free Apple Devices app from the Microsoft Store and open this program again."));
                    return;
                }
            }
            var serial = await ClienteIPhone.PrimeiroNoCaboAsync();
            if (serial == null)
            {
                _recusado = null;
                Desconectar(T("Conecte o iPhone pelo cabo USB", "Connect your iPhone with a USB cable"), T("Desbloqueie a tela e toque em Confiar. Se ele já está plugado, tire o cabo, espere 5 segundos e plugue de novo.", "Unlock the screen and tap Trust. If it is already plugged in, unplug the cable, wait 5 seconds and plug it back in."));
                return;
            }
            if (_iphone?.Serial == serial || _recusado == serial) return;
            Desconectar(T("Conectando…", "Connecting…"), "");
            _iphone = await ClienteIPhone.ConectarAsync(serial, m => Dispatcher.Invoke(() => Detalhar(m)));
            await CarregarAsync();
        }
        catch (ConfiancaNegadaException e)
        {
            _recusado = await ClienteIPhone.PrimeiroNoCaboAsync(); // não repete o aviso no iPhone até o cabo sair
            Desconectar(T("O iPhone não confiou neste computador", "The iPhone did not trust this computer"), e.Message);
        }
        catch (Exception e)
        {
            Desconectar(T("Não consegui ler o iPhone", "Could not read the iPhone"), T($"{e.Message} Deixe a tela desbloqueada. Vou tentar de novo sozinho.", $"{e.Message} Keep the screen unlocked. Trying again automatically."));
        }
        finally { _ocupado = false; }
    }

    private async Task CarregarAsync()
    {
        var c = _iphone!;
        TxtAparelho.Text = c.Nome.ToUpper();
        Detalhar(T("Lendo os vídeos e as fotos…", "Reading videos and photos…"));
        var videos = await c.ListarAsync();
        Dictionary<string, TimeSpan> duracoes = [];
        int nuvem = 0;
        try
        {
            // Antes de mostrar, para nada apagado ou oculto no iPhone aparecer aqui.
            (duracoes, nuvem, var fora) = await c.LerCatalogoAsync(videos);
            videos.RemoveAll(v => fora.Contains(v.Caminho));
        }
        catch (Exception) { /* o catálogo muda entre versões do iOS; a lista funciona sem ele */ }
        _itens = [.. videos.Select(v => new ItemVideo(v, x => c.MiniaturaAsync(x)))];
        foreach (var i in _itens)
            if (duracoes.TryGetValue(i.Video.Caminho, out var d)) i.Duracao = Duracao(d);
        Mostrar();
        var normais = videos.Where(v => !v.Foto && !v.LivePhoto && (!v.Proxy || v.SemOriginal)).ToList();
        var fotos = videos.Where(v => v.Foto).ToList();
        var bmd = normais.Count(v => v.Origem == Origem.Blackmagic);
        Detalhar($"{Contar(normais.Count, "vídeo", "vídeos", "video", "videos")} ({ItemVideo.Formatar(normais.Sum(v => v.Tamanho))}), {Contar(fotos.Count, "foto", "fotos", "photo", "photos")} ({ItemVideo.Formatar(fotos.Sum(v => v.Tamanho))})"
            + (c.TemBlackmagic ? T($", {bmd} no Blackmagic Camera.", $", {bmd} in Blackmagic Camera.") : ".")
            + (nuvem > 0 ? T($" Outros {nuvem} só no iCloud: abra-os no app Fotos.", $" {nuvem} more only in iCloud: open them in the Photos app.") : ""), $"{c.Modelo}, iOS {c.VersaoIos}. ");
        foreach (var i in _itens.Where(i => i.Video.Origem == Origem.Blackmagic).ToList())
            if (await c.InfoVideoAsync(i.Video) is { } m) { i.Info = m; i.Tecnico = m.Resumo; i.Formato = m.Curto; i.Duracao = Duracao(m.Duracao); }
        if (_iphone == c) MontarFormatos();
    }

#if DEBUG
    /// <summary>Lista inventada, para os prints da página do projeto: DEMO=pasta com imagens .jpg.</summary>
    private void Demonstrar(string pasta)
    {
        if (_itens.Count > 0) return;
        var fotos = Directory.GetFiles(pasta, "*.jpg");
        Array.Sort(fotos);
        for (int n = 0; n < fotos.Length; n++)
        {
            var (arquivo, bmd) = (fotos[n], n % 2 == 1);
            var v = new Video(bmd ? $"/Documents/A001_1220{n:00}10_C{n:000}.mov" : $"/DCIM/100APPLE/IMG_{2000 + n * 7}.MOV", 48_000_000L + n * n * 37_000_000L, new DateTime(2026, 12, 20, 9, 12, 0).AddHours(-n * 19), false)
                { Origem = bmd ? Origem.Blackmagic : Origem.Fotos };
            _itens.Add(new ItemVideo(v, async _ => await File.ReadAllBytesAsync(arquivo)) { Duracao = Duracao(TimeSpan.FromSeconds(14 + n * 23)), Formato = bmd ? (n % 4 == 1 ? "4K · 60 fps" : "4K · 24 fps") : "" });
        }
        TxtAparelho.Text = T("IPHONE DE EXEMPLO", "SAMPLE IPHONE");
        Detalhar(T("9 vídeos, 9 no Blackmagic Camera.", "9 videos, 9 in Blackmagic Camera."), "iPhone 13, iOS 27. ");
        Mostrar();
    }
#endif

    private static string Duracao(TimeSpan d) => d.ToString(d.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    private void Desconectar(string titulo, string detalhe)
    {
        if (_iphone != null)
        {
            _iphone.Dispose();
            _iphone = null;
            _itens = [];
            Mostrar();
        }
        TxtAparelho.Text = titulo.ToUpper();
        Detalhar(detalhe);
        MostrarVazio();
    }

    private void Detalhar(string texto, string modelo = "")
    {
        (RunModelo.Text, RunDetalhe.Text) = (modelo, texto);
        TxtDetalhe.ToolTip = texto == "" ? null : modelo + texto;
    }

    private Origem Escolhida => RbBlackmagic.IsChecked == true ? Origem.Blackmagic : Origem.Fotos;

    /// <summary>Texto no lugar da lista quando não há nada para mostrar.</summary>
    private void MostrarVazio()
    {
        bool vazio = _iphone != null && Lista.Items.Count == 0;
        Vazio.Visibility = vazio ? Visibility.Visible : Visibility.Collapsed;
        if (!vazio) return;
        bool ha = _itens.Any(i => i.Video.Origem == Escolhida);
        (TxtVazio.Text, TxtVazioDetalhe.Text) = ha ? (T("NADA COM ESTES FILTROS", "NOTHING MATCHES THESE FILTERS"), T("Mude os filtros acima para ver mais.", "Change the filters above to see more.")) : Escolhida switch
        {
            Origem.Blackmagic when _iphone?.TemBlackmagic != true => (T("BLACKMAGIC CAMERA NÃO ENCONTRADO", "BLACKMAGIC CAMERA NOT FOUND"), T("Instale o app no iPhone e grave um clipe.", "Install the app on your iPhone and record a clip.")),
            _ => (T("NADA AQUI AINDA", "NOTHING HERE YET"), T("Grave ou fotografe no iPhone e clique em Atualizar.", "Record a video or take a photo on your iPhone and click Refresh."))
        };
    }

    private void Mostrar()
    {
        var desde = CbPeriodo.SelectedIndex switch
        {
            1 => DateTime.Now.AddDays(-7), 2 => DateTime.Now.AddDays(-30), 3 => DateTime.Now.AddYears(-1), _ => DateTime.MinValue
        };
        var q = _itens.Where(i => i.Video.Data >= desde && i.Video.Origem == Escolhida && PassaNoFiltro(i));
        bool bmd = Escolhida == Origem.Blackmagic;
        FiltroTipo.Visibility = bmd ? Visibility.Collapsed : Visibility.Visible;
        FiltroFormato.Visibility = FiltroArquivo.Visibility = bmd ? Visibility.Visible : Visibility.Collapsed;
        TxtDestino.Text = (bmd ? 0 : CbTipo.SelectedIndex) switch
        {
            1 => T("AS FOTOS SERÃO COPIADAS PARA:", "PHOTOS WILL BE COPIED TO:"), 2 => T("OS ARQUIVOS SERÃO COPIADOS PARA:", "FILES WILL BE COPIED TO:"), _ => T("OS VÍDEOS SERÃO COPIADOS PARA:", "VIDEOS WILL BE COPIED TO:")
        };
        Lista.ItemsSource = (CbOrdem.SelectedIndex switch
        {
            1 => q.OrderBy(i => i.Video.Data), 2 => q.OrderByDescending(i => i.Video.Tamanho),
            3 => q.OrderBy(i => i.Video.Tamanho), _ => q.OrderByDescending(i => i.Video.Data)
        }).ToList();
        AtualizarBotao();
        MostrarVazio();
    }

    /// <summary>Põe no filtro só as combinações de resolução e fps que existem no tipo de arquivo escolhido, e mantém a que estava marcada.</summary>
    private void MontarFormatos()
    {
        var antes = CbFormato.SelectedIndex > 0 ? ((ComboBoxItem)CbFormato.SelectedItem).Tag as string : null;
        while (CbFormato.Items.Count > 1) CbFormato.Items.RemoveAt(1);
        foreach (var f in _itens.Where(i => i.Info != null && DoArquivo(i.Video)).Select(i => i.Info!).OrderByDescending(m => m.Linhas).ThenByDescending(m => m.Fps).Select(m => m.Tamanho).Distinct())
            CbFormato.Items.Add(new ComboBoxItem { Content = f.ToUpperInvariant(), Tag = f, IsSelected = f == antes });
        if (CbFormato.SelectedIndex < 0) CbFormato.SelectedIndex = 0;
    }

    private bool DoArquivo(Video v) => CbArquivo.SelectedIndex switch { 1 => v.Proxy, 2 => true, _ => !v.Proxy || v.SemOriginal }; // clipes, proxies, tudo

    /// <summary>Cada origem tem os seus filtros: Tipo nas fotos e vídeos do iPhone, Formato e Arquivo no Blackmagic Camera.</summary>
    private bool PassaNoFiltro(ItemVideo i)
    {
        var v = i.Video;
        if (v.Origem == Origem.Blackmagic)
            return DoArquivo(v) && (CbFormato.SelectedIndex <= 0 || i.Info?.Tamanho == ((ComboBoxItem)CbFormato.SelectedItem).Tag as string);
        int tipo = CbTipo.SelectedIndex; // vídeos, fotos, fotos e vídeos, vídeos + live
        return v.Foto ? tipo is 1 or 2 : tipo != 1 && (tipo == 3 || !v.LivePhoto);
    }

    private void AtualizarBotao()
    {
        var sel = Lista.SelectedItems.Cast<ItemVideo>().ToList();
        BtnCopiar.IsEnabled = sel.Count > 0 && _copia == null;
        BtnCopiar.Tag = sel.Count == 0 ? T("COPIAR PARA O PC", "COPY TO PC") : T($"COPIAR {sel.Count} PARA O PC", $"COPY {sel.Count} TO PC");
        BtnSelecionar.Content = sel.Count == 0 ? T("SELECIONAR TODOS", "SELECT ALL") : T("LIMPAR SELEÇÃO", "CLEAR SELECTION");
        BtnSelecionar.IsEnabled = Lista.Items.Count > 0 && _copia == null;
        if (_copia == null) TxtStatus.Text = sel.Count == 0 ? "" : $"{Contar(sel.Count, "item", "itens", "item", "items")}, {ItemVideo.Formatar(sel.Sum(i => i.Video.Tamanho))}";
    }

    private async void Copiar(object s, RoutedEventArgs e)
    {
        if (_iphone is not { } c || _ocupado) return;
        var sel = Lista.SelectedItems.Cast<ItemVideo>().ToList();
        long total = Math.Max(1, sel.Sum(i => i.Video.Tamanho)), feito = 0;
        int copiados = 0, existiam = 0;
        string fim = "";
        var falhas = new List<string>();
        _ocupado = true;
        _copia = new();
        AtualizarBotao();
        Lista.IsEnabled = BtnAtualizar.IsEnabled = false;
        PainelCopia.Visibility = Visibility.Visible;
        PainelPasta.Visibility = Visibility.Collapsed;
        var relogio = Stopwatch.StartNew();
        try
        {
            foreach (var (item, n) in sel.Select((x, k) => (x, k + 1)))
            {
                var antes = feito;
                var prog = new Progress<long>(lido =>
                {
                    if (_copia == null) return;
                    Barra.Value = 100.0 * (antes + lido) / total;
                    TxtCopia.Text = $"{T("Copiando", "Copying")} {n} {T("de", "of")} {sel.Count}: {item.Nome} ({(antes + lido) / 1e6 / Math.Max(0.1, relogio.Elapsed.TotalSeconds):0} MB/s)";
                });
                try
                {
                    item.Falhou = false;
                    var r = await c.CopiarAsync(item.Video, Path.Combine(_pasta, item.Video.Subpasta), prog, _copia.Token);
                    if (r.Resultado == ResultadoCopia.Copiado) { copiados++; item.Situacao = T("Copiado e verificado", "Copied and verified"); }
                    else { existiam++; item.Situacao = T("Já estava no PC", "Already on the PC"); }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    falhas.Add($"{item.Nome}: {ex.Message}");
                    item.Situacao = T("Falhou", "Failed");
                    item.Falhou = true;
                    if (await ClienteIPhone.PrimeiroNoCaboAsync() == null) break; // cabo removido
                }
                feito += item.Video.Tamanho;
            }
            fim = T($"{copiados} copiados e verificados, {existiam} já estavam no PC, {falhas.Count} falharam.", $"{copiados} copied and verified, {existiam} already on the PC, {falhas.Count} failed.");
        }
        catch (OperationCanceledException) { fim = T($"Cancelado. Arquivos já copiados: {copiados}.", $"Canceled. Files already copied: {copiados}."); }
        finally
        {
            _copia = null;
            _ocupado = false;
            Lista.IsEnabled = BtnAtualizar.IsEnabled = true;
            PainelCopia.Visibility = Visibility.Collapsed;
            PainelPasta.Visibility = Visibility.Visible;
            AtualizarBotao();
            TxtStatus.Text = fim;
        }
        if (falhas.Count > 0)
            MessageBox.Show(this, string.Join("\n", falhas.Take(15)), T("Alguns arquivos não foram copiados", "Some files were not copied"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Espelhar(object s, RoutedEventArgs e)
    {
        if (Espelhamento.Abrir() is { } erro) MessageBox.Show(this, erro, T("Espelhar tela", "Mirror screen"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void MudarPasta(object s, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = T("Onde guardar os arquivos?", "Where should the files be saved?") };
        if (d.ShowDialog(this) != true) return;
        _pasta = d.FolderName;
        TxtPasta.Text = _pasta;
    }

    private void AbrirPasta(object s, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_pasta);
        Process.Start(new ProcessStartInfo(_pasta) { UseShellExecute = true });
    }

    private async void Atualizar(object s, RoutedEventArgs e)
    {
        if (_ocupado) return;
        Desconectar(T("Atualizando…", "Refreshing…"), "");
        await VerificarAsync();
    }

    private void Cancelar(object s, RoutedEventArgs e) => _copia?.Cancel();
    private void SelecionarTodos(object s, RoutedEventArgs e)
    {
        if (Lista.SelectedItems.Count == 0) Lista.SelectAll(); else Lista.UnselectAll();
    }

    private void SelecaoMudou(object s, SelectionChangedEventArgs e) => AtualizarBotao();
    private void MudarArquivo(object s, RoutedEventArgs e) { if (IsLoaded) { MontarFormatos(); Mostrar(); } }
    private void Filtrar(object s, RoutedEventArgs e) { if (IsLoaded) Mostrar(); }

    private void AoFechar(object? s, System.ComponentModel.CancelEventArgs e)
    {
        if (_copia != null && MessageBox.Show(this, T("Há uma cópia em andamento. Fechar mesmo assim?", "Files are still being copied. Close anyway?"), T("Cópia em andamento", "Copy in progress"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) { e.Cancel = true; return; }
        _copia?.Cancel();
        Espelhamento.Fechar();
        _relogio.Stop();
    }
}
