using static Nucleo.Idioma;
namespace Nucleo;

public enum Origem { Fotos, Blackmagic }

/// <summary>Um vídeo ou uma foto que está no iPhone.</summary>
public sealed record Video(string Caminho, long Tamanho, DateTime Data, bool LivePhoto)
{
    public string Nome => Caminho[(Caminho.LastIndexOf('/') + 1)..];
    public Origem Origem { get; init; }
    public bool Foto { get; init; }

    /// <summary>Clipe leve que o Blackmagic Camera grava junto do original, na pasta Proxy.</summary>
    public bool Proxy { get; init; }

    /// <summary>Proxy cujo original não está mais no iPhone.</summary>
    public bool SemOriginal { get; init; }

    /// <summary>Sempre no calendário comum: em tailandês ou árabe o Windows escreveria outro ano.</summary>
    public static string PastaDoMes(DateTime d) => d.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Subpasta de destino. "Proxy" ao lado do original é o arranjo que o DaVinci Resolve usa.</summary>
    public string Subpasta => (Origem, Proxy) switch
    {
        (Origem.Blackmagic, true) => Path.Combine("Blackmagic", PastaDoMes(Data), "Proxy"),
        (Origem.Blackmagic, false) => Path.Combine("Blackmagic", PastaDoMes(Data)),
        _ when Foto => Path.Combine(T("Fotos", "Photos"), PastaDoMes(Data)),
        _ => PastaDoMes(Data)
    };
}

public enum ResultadoCopia { Copiado, JaExistia }

public sealed record Copia(ResultadoCopia Resultado, string Destino, string Sha256);
