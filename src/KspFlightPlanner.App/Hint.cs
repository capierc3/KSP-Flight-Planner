using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace KspFlightPlanner.App;

/// <summary>
/// Grey example text shown inside an empty text box (<c>app:Hint.Text="e.g. Geology and ice"</c>), so a field says
/// what it's for at a glance. It goes as soon as anything is typed.
/// </summary>
public static class Hint
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Hint), new PropertyMetadata(null, OnTextChanged));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        box.Loaded -= Refresh; box.Loaded += Refresh;
        box.TextChanged -= Refresh; box.TextChanged += Refresh;
        box.IsVisibleChanged -= Refresh; box.IsVisibleChanged += Refresh;
        if (box.IsLoaded) Update(box);
    }

    private static void Refresh(object sender, EventArgs e) => Update((TextBox)sender);
    private static void Refresh(object sender, DependencyPropertyChangedEventArgs e) => Update((TextBox)sender);

    private static void Update(TextBox box)
    {
        if (AdornerLayer.GetAdornerLayer(box) is not { } layer) return;
        var existing = layer.GetAdorners(box)?.OfType<HintAdorner>().FirstOrDefault();
        var show = box.IsVisible && string.IsNullOrEmpty(box.Text) && !string.IsNullOrEmpty(GetText(box));
        if (show && existing is null) layer.Add(new HintAdorner(box));
        else if (!show && existing is not null) layer.Remove(existing);
        else existing?.InvalidateVisual();
    }

    private sealed class HintAdorner : Adorner
    {
        public HintAdorner(TextBox box) : base(box) => IsHitTestVisible = false;

        protected override void OnRender(DrawingContext dc)
        {
            var box = (TextBox)AdornedElement;
            var brush = (box.TryFindResource("TextFillColorTertiaryBrush") as Brush) ?? Brushes.Gray;
            var text = new FormattedText(GetText(box) ?? "", CultureInfo.CurrentCulture, box.FlowDirection,
                new Typeface(box.FontFamily, FontStyles.Italic, FontWeights.Normal, box.FontStretch), box.FontSize, brush,
                VisualTreeHelper.GetDpi(box).PixelsPerDip)
            {
                MaxTextWidth = Math.Max(1, box.ActualWidth - box.Padding.Left - box.Padding.Right - 16),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            var left = box.Padding.Left + box.BorderThickness.Left + 2;
            var top = box.AcceptsReturn ? box.Padding.Top + box.BorderThickness.Top + 1 : (box.ActualHeight - text.Height) / 2;
            dc.DrawText(text, new Point(left, top));
        }
    }
}
