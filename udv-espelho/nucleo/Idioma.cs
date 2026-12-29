using System.Globalization;

namespace Nucleo;

/// <summary>Português quando o Windows está em português (Brasil ou Portugal); inglês em qualquer outro idioma.</summary>
public static class Idioma
{
    public static bool Portugues { get; private set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt";

    /// <summary>Escolhe o texto do idioma em uso.</summary>
    public static string T(string pt, string en) => Portugues ? pt : en;

    /// <summary>Quantidade com a palavra no singular ou no plural.</summary>
    public static string Contar(int n, string pt, string pts, string en, string ens) => $"{n:N0} {(n == 1 ? T(pt, en) : T(pts, ens))}";

    /// <summary>Troca o idioma à mão, com os números e as datas dele: "pt" ou "en". Chame antes de abrir janelas.</summary>
    public static void Forcar(string lingua)
    {
        Portugues = lingua.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo(Portugues ? "pt-BR" : "en-US");
    }
}
