using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace KspFlightPlanner.App.Controls;

/// <summary>
/// A to-scale side view of a closed orbit for a vessel's report: the body as a disc, the orbit as an ellipse with the body
/// at one focus, periapsis on the right and apoapsis on the left, each marked with its altitude.
/// </summary>
public sealed class OrbitSketch : FrameworkElement
{
    public static readonly DependencyProperty PeriapsisRadiusProperty = Register(nameof(PeriapsisRadius), 0.0);
    public static readonly DependencyProperty ApoapsisRadiusProperty = Register(nameof(ApoapsisRadius), 0.0);
    public static readonly DependencyProperty BodyRadiusProperty = Register(nameof(BodyRadius), 0.0);
    public static readonly DependencyProperty BodyNameProperty = Register(nameof(BodyName), "");
    public static readonly DependencyProperty BodyBrushProperty = Register<Brush>(nameof(BodyBrush), Brushes.SlateGray);
    public static readonly DependencyProperty OrbitBrushProperty = Register<Brush>(nameof(OrbitBrush), Brushes.LimeGreen);
    public static readonly DependencyProperty ForegroundProperty = Register<Brush>(nameof(Foreground), Brushes.Gray);

    /// <summary>Periapsis and apoapsis as radii from the body's centre (m).</summary>
    public double PeriapsisRadius { get => (double)GetValue(PeriapsisRadiusProperty); set => SetValue(PeriapsisRadiusProperty, value); }
    public double ApoapsisRadius { get => (double)GetValue(ApoapsisRadiusProperty); set => SetValue(ApoapsisRadiusProperty, value); }
    public double BodyRadius { get => (double)GetValue(BodyRadiusProperty); set => SetValue(BodyRadiusProperty, value); }
    public string BodyName { get => (string)GetValue(BodyNameProperty); set => SetValue(BodyNameProperty, value); }
    public Brush BodyBrush { get => (Brush)GetValue(BodyBrushProperty); set => SetValue(BodyBrushProperty, value); }
    public Brush OrbitBrush { get => (Brush)GetValue(OrbitBrushProperty); set => SetValue(OrbitBrushProperty, value); }

    /// <summary>Label colour (the theme's secondary text).</summary>
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double rp = PeriapsisRadius, ra = ApoapsisRadius, body = BodyRadius;
        if (rp <= 0 || ra < rp || body <= 0 || ActualWidth < 40 || ActualHeight < 40) return;

        // Ellipse with the body at the focus: semi-major a, focus offset c, semi-minor b.
        var a = (rp + ra) / 2;
        var c = a - rp;
        var b = Math.Sqrt(rp * ra);
        const double margin = 18;
        var scale = Math.Min((ActualWidth - 2 * margin) / (2 * Math.Max(a, body)), (ActualHeight - 2 * margin) / (2 * Math.Max(b, body)));
        // The body sits where the ellipse's focus is; the ellipse's centre is c to the left of it. Centre the whole drawing.
        var focus = new Point(ActualWidth / 2 + c * scale, ActualHeight / 2);

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var grid = new Pen(Foreground, 0.5) { DashStyle = DashStyles.Dot };
        dc.DrawLine(grid, new Point(margin / 2, focus.Y), new Point(ActualWidth - margin / 2, focus.Y));

        dc.DrawEllipse(BodyBrush, null, focus, body * scale, body * scale);
        dc.DrawEllipse(null, new Pen(OrbitBrush, 1.6), new Point(focus.X - c * scale, focus.Y), a * scale, b * scale);

        var pe = new Point(focus.X + rp * scale, focus.Y);
        var ap = new Point(focus.X - ra * scale, focus.Y);
        dc.DrawEllipse(OrbitBrush, null, pe, 3, 3);
        dc.DrawEllipse(OrbitBrush, null, ap, 3, 3);

        Label(dc, $"Pe {Km(rp - body)}", pe, right: true, dpi);
        Label(dc, $"Ap {Km(ra - body)}", ap, right: false, dpi);
        var name = Text(BodyName, dpi, Foreground);
        dc.DrawText(name, new Point(focus.X - name.Width / 2, ActualHeight - name.Height));
    }

    private void Label(DrawingContext dc, string text, Point at, bool right, double dpi)
    {
        var label = Text(text, dpi, Foreground);
        var x = right ? Math.Min(at.X - label.Width, ActualWidth - label.Width) : Math.Max(at.X, 0);
        dc.DrawText(label, new Point(x, at.Y - label.Height - 4));
    }

    private static FormattedText Text(string text, double dpi, Brush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Cascadia Mono, Consolas"), 10.5, brush, dpi);

    private static string Km(double metres) => (metres / 1000).ToString("#,0.#", CultureInfo.CurrentCulture) + " km";

    private static DependencyProperty Register<T>(string name, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(OrbitSketch), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));
}
