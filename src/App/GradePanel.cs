using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Janela;

/// <summary>Grade de colunas iguais que só cria os cartões que estão na tela, para listas com milhares de vídeos.</summary>
public sealed class GradePanel : VirtualizingPanel, IScrollInfo
{
    public double LarguraMinima { get; set; } = 140;
    public double AlturaItem { get; set; } = 150;
    /// <summary>Espaço livre depois da última linha, para ela não ficar embaixo do esmaecimento.</summary>
    public double Folga { get; set; } = 60;

    private Size _area, _total;
    private double _y;

    private int Colunas(double largura) => Math.Max(1, (int)(largura / LarguraMinima));

    protected override Size MeasureOverride(Size area)
    {
        if (double.IsInfinity(area.Width)) area.Width = LarguraMinima * 6;
        if (double.IsInfinity(area.Height)) area.Height = AlturaItem * 3;
        var filhos = InternalChildren; // precisa vir antes do gerador, que só existe depois disto
        var gerador = ItemContainerGenerator;
        int n = ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0, col = Colunas(area.Width);
        var total = new Size(area.Width, n == 0 ? 0 : (n + col - 1) / col * AlturaItem + Folga);
        _y = Math.Clamp(_y, 0, Math.Max(0, total.Height - area.Height));
        if (total != _total || area != _area) { (_total, _area) = (total, area); ScrollOwner?.InvalidateScrollInfo(); }

        // Uma linha a mais de cada lado, para as setas do teclado sempre acharem o vizinho.
        int primeiro = Math.Max(0, (int)(_y / AlturaItem) - 1) * col;
        int ultimo = Math.Min(n - 1, ((int)((_y + area.Height) / AlturaItem) + 2) * col - 1);
        for (int i = filhos.Count - 1; i >= 0; i--)
        {
            var pos = new GeneratorPosition(i, 0);
            int item = gerador.IndexFromGeneratorPosition(pos);
            if ((item >= primeiro && item <= ultimo) || filhos[i].IsKeyboardFocusWithin) continue;
            gerador.Remove(pos, 1);
            RemoveInternalChildRange(i, 1);
        }
        if (ultimo < primeiro) return area;
        var celula = new Size(area.Width / col, AlturaItem);
        var inicio = gerador.GeneratorPositionFromIndex(primeiro);
        int k = inicio.Offset == 0 ? inicio.Index : inicio.Index + 1;
        using (gerador.StartAt(inicio, GeneratorDirection.Forward, true))
            for (int i = primeiro; i <= ultimo; i++, k++)
            {
                var f = (UIElement)gerador.GenerateNext(out bool novo);
                if (novo)
                {
                    if (k >= filhos.Count) AddInternalChild(f); else InsertInternalChild(k, f);
                    gerador.PrepareItemContainer(f);
                }
                f.Measure(celula);
            }
        return area;
    }

    protected override Size ArrangeOverride(Size area)
    {
        int col = Colunas(area.Width);
        double w = area.Width / col;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int item = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            InternalChildren[i].Arrange(new Rect(item % col * w, item / col * AlturaItem - _y, w, AlturaItem));
        }
        return area;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        if (args.Action == NotifyCollectionChangedAction.Reset) _y = 0;
        else if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace)
            RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
        base.OnItemsChanged(sender, args);
    }

    protected override void BringIndexIntoView(int index)
    {
        double topo = index / Colunas(_area.Width) * AlturaItem;
        if (topo < _y) SetVerticalOffset(topo);
        else if (topo + AlturaItem + Folga > _y + _area.Height) SetVerticalOffset(topo + AlturaItem + Folga - _area.Height);
        UpdateLayout();
    }

    public Rect MakeVisible(Visual visual, Rect r)
    {
        for (int i = 0; i < InternalChildren.Count; i++)
            if (InternalChildren[i] == visual || InternalChildren[i].IsAncestorOf(visual))
            {
                BringIndexIntoView(ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0)));
                break;
            }
        return r;
    }

    public void SetVerticalOffset(double y)
    {
        y = Math.Clamp(y, 0, Math.Max(0, _total.Height - _area.Height));
        if (y == _y) return;
        _y = y;
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateMeasure();
    }

    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public ScrollViewer? ScrollOwner { get; set; }
    public double ExtentWidth => _total.Width;
    public double ExtentHeight => _total.Height;
    public double ViewportWidth => _area.Width;
    public double ViewportHeight => _area.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _y;
    public void LineUp() => SetVerticalOffset(_y - 40);
    public void LineDown() => SetVerticalOffset(_y + 40);
    public void PageUp() => SetVerticalOffset(_y - _area.Height * .9);
    public void PageDown() => SetVerticalOffset(_y + _area.Height * .9);
    public void MouseWheelUp() => SetVerticalOffset(_y - 90);
    public void MouseWheelDown() => SetVerticalOffset(_y + 90);
    public void LineLeft() { }
    public void LineRight() { }
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void SetHorizontalOffset(double x) { }
}
