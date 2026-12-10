using System.Windows;
using System.Windows.Media;
using GenPaintsClient.Core;

namespace GenPaintsClient.Controls;

// the little coloured ball next to people. drawn by hand instead of a template because
// templates were slow with big channels
public sealed class StatusOrb : FrameworkElement
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(UserStatus), typeof(StatusOrb),
        new FrameworkPropertyMetadata(UserStatus.Available, FrameworkPropertyMetadataOptions.AffectsRender));

    public UserStatus Status { get => (UserStatus)GetValue(StatusProperty); set => SetValue(StatusProperty, value); }

    private static readonly Dictionary<UserStatus, (Brush fill, Pen rim)> Cache = new();

    public static (Color light, Color mid, Color dark) Palette(UserStatus s) => s switch
    {
        UserStatus.Available => (Color.FromRgb(0xC8, 0xF7, 0x8E), Color.FromRgb(0x5C, 0xC2, 0x1E), Color.FromRgb(0x2E, 0x7D, 0x0A)),
        UserStatus.Busy => (Color.FromRgb(0xFF, 0xB4, 0xA8), Color.FromRgb(0xE0, 0x35, 0x22), Color.FromRgb(0x8E, 0x14, 0x0A)),
        UserStatus.Away or UserStatus.BeRightBack => (Color.FromRgb(0xFF, 0xE9, 0x9E), Color.FromRgb(0xF5, 0xA6, 0x1C), Color.FromRgb(0xA8, 0x62, 0x02)),
        _ => (Color.FromRgb(0xF4, 0xF4, 0xF4), Color.FromRgb(0xB8, 0xB8, 0xB8), Color.FromRgb(0x7A, 0x7A, 0x7A)),
    };

    private static (Brush, Pen) Get(UserStatus s)
    {
        if (Cache.TryGetValue(s, out var v)) return v;
        var (l, m, d) = Palette(s);
        var fill = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.4, 0.3),
            Center = new Point(0.45, 0.4),
            RadiusX = 0.7, RadiusY = 0.7,
            GradientStops = { new GradientStop(l, 0), new GradientStop(m, 0.55), new GradientStop(d, 1) }
        };
        fill.Freeze();
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xC0, d.R, d.G, d.B)), 0.8);
        pen.Freeze();
        v = (fill, pen);
        Cache[s] = v;
        return v;
    }

    private static readonly Brush Gloss = Freeze(new LinearGradientBrush(Color.FromArgb(0xE0, 255, 255, 255), Color.FromArgb(0x10, 255, 255, 255), 90));
    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    protected override Size MeasureOverride(Size availableSize) => new(12, 12);

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) size = 12;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2 - 1;
        var (fill, rim) = Get(Status);
        dc.DrawEllipse(fill, rim, c, r, r);
        dc.DrawEllipse(Gloss, null, new Point(c.X, c.Y - r * 0.38), r * 0.62, r * 0.42);

        if (Status == UserStatus.Busy)
            dc.DrawRectangle(Brushes.White, null, new Rect(c.X - r * 0.5, c.Y - r * 0.13, r, r * 0.3));
    }
}
