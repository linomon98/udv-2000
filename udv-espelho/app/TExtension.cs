using System.Windows.Markup;

namespace Janela;

/// <summary>Texto nos dois idiomas dentro do XAML: {l:T 'português', 'English'}.</summary>
public sealed class TExtension(string pt, string en) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider servicos) => Nucleo.Idioma.T(pt, en);
}

/// <summary>Medida que muda com o idioma, para a palavra em inglês caber no mesmo lugar: {l:Medida 29, 22}.</summary>
public sealed class MedidaExtension(double pt, double en) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider servicos) => Nucleo.Idioma.Portugues ? pt : en;
}
