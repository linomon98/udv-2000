using static Nucleo.Idioma;
using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;
using Nucleo;

namespace Janela;

/// <summary>Um vídeo na lista. A miniatura só é pedida quando a linha aparece na tela.</summary>
public sealed class ItemVideo(Video video, Func<Video, Task<byte[]?>> buscarMiniatura) : INotifyPropertyChanged
{
    private BitmapImage? _mini;
    private bool _pedida;
    private string _situacao = "", _duracao = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    public Video Video { get; } = video;
    public string Nome => Video.Nome;
    private string _tecnico = "";
    public string Tecnico { get => _tecnico; set { _tecnico = value; Avisar(nameof(Dica)); } }
    public string Selo => Video.Origem == Origem.Blackmagic ? "Blackmagic\nCamera" : "";
    private string _formato = "";
    /// <summary>Codec, tamanho e fps em poucas letras, sobre a miniatura.</summary>
    public string Formato { get => _formato; set { _formato = value; Avisar(nameof(Formato)); } }
    public string Dica => string.Join("\n", new[] { Nome, _tecnico, Video.SemOriginal ? T("O original não está mais no iPhone, só o proxy", "The original is no longer on the iPhone, only the proxy") : "" }.Where(t => t != ""));
    public string Data => Video.Data.ToString("g");
    /// <summary>Codec, resolução e fps, quando já foram lidos do clipe.</summary>
    public InfoMov? Info { get; set; }
    public string Marca => Video.SemOriginal ? T("SÓ PROXY", "PROXY ONLY") : Video.Proxy ? "PROXY" : Video.LivePhoto ? "LIVE" : "";
    public string Resumo => Video.Foto ? $"{Path.GetExtension(Nome)[1..].ToUpperInvariant()} · {Tamanho}" : _duracao == "" ? Tamanho : $"{_duracao} · {Tamanho}";
    public string Tamanho => Formatar(Video.Tamanho);
    public string Duracao { get => _duracao; set { _duracao = value; Avisar(nameof(Resumo)); } }
    public bool Falhou { get => _falhou; set { _falhou = value; Avisar(nameof(Falhou)); } }
    private bool _falhou;
    public string Situacao { get => _situacao; set { _situacao = value; Avisar(nameof(Situacao)); } }

    public BitmapImage? Miniatura
    {
        get
        {
            if (!_pedida) { _pedida = true; _ = CarregarAsync(); }
            return _mini;
        }
    }

    private async Task CarregarAsync()
    {
        try
        {
            if (await buscarMiniatura(Video) is not { } dados) return;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            if (dados[0] == 0xFF) b.DecodePixelWidth = 300;
            b.StreamSource = new MemoryStream(dados);
            b.EndInit();
            b.Freeze();
            _mini = b;
            Avisar(nameof(Miniatura));
        }
        catch (Exception) { /* sem miniatura, o vídeo continua na lista */ }
    }

    private void Avisar(string p) => PropertyChanged?.Invoke(this, new(p));

    public static string Formatar(long b) => b switch
    {
        >= 1_000_000_000 => $"{b / 1e9:0.00} GB",
        >= 1_000_000 => $"{b / 1e6:0} MB",
        _ => $"{b / 1e3:0} KB"
    };
}
