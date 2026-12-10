using System.Windows;
using System.Windows.Media;
using GenPaintsClient.Core;

namespace GenPaintsClient.Controls;

// the big shiny picture frame (green = online, red = busy etc)
// if theres no picture we draw a little person silhouette, colour picked from the nick so everyone looks different
public sealed class DisplayPicture : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(ImageSource), typeof(DisplayPicture),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(UserStatus), typeof(DisplayPicture),
        new FrameworkPropertyMetadata(UserStatus.Available, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty NickProperty = DependencyProperty.Register(
        nameof(Nick), typeof(string), typeof(DisplayPicture),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsGroupProperty = DependencyProperty.Register(
        nameof(IsGroup), typeof(bool), typeof(DisplayPicture),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public ImageSource Source { get => (ImageSource)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public UserStatus Status { get => (UserStatus)GetValue(StatusProperty); set => SetValue(StatusProperty, value); }
    public string Nick { get => (string)GetValue(NickProperty); set => SetValue(NickProperty, value); }
    public bool IsGroup { get => (bool)GetValue(IsGroupProperty); set => SetValue(IsGroupProperty, value); }

    protected override Size MeasureOverride(Size s)
    {
        double w = double.IsNaN(Width) ? 64 : Width, h = double.IsNaN(Height) ? 64 : Height;
        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double S = Math.Min(ActualWidth, ActualHeight);
        if (S < 8) return;
        double R = Math.Max(3, S * 0.13);
        double T = Math.Max(3, Math.Round(S * 0.075));
        var outer = new Rect(1, 1, S - 2, S - 2);

        // soft shadow
        for (int i = 3; i >= 1; i--)
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(18 * (4 - i)), 0, 30, 60)), null,
                new Rect(outer.X - i * 0.5 + 0.5, outer.Y + i * 0.6, outer.Width + i - 1, outer.Height + i * 0.4), R + i, R + i);

        // frame
        var (light, mid, dark) = StatusOrb.Palette(Status);
        var frame = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
            GradientStops = { new GradientStop(light, 0), new GradientStop(mid, 0.5), new GradientStop(dark, 1) }
        };
        dc.DrawRoundedRectangle(frame, new Pen(new SolidColorBrush(Color.FromArgb(0x90, (byte)(dark.R / 2), (byte)(dark.G / 2), (byte)(dark.B / 2))), 1), outer, R, R);

        // frame gloss (top half)
        var glossGeo = new RectangleGeometry(new Rect(outer.X + 1, outer.Y + 1, outer.Width - 2, outer.Height * 0.48), R - 1, R - 1);
        dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(0xC0, 255, 255, 255), Color.FromArgb(0x18, 255, 255, 255), 90), null, glossGeo);

        // picture well
        var well = new Rect(outer.X + T, outer.Y + T, outer.Width - 2 * T, outer.Height - 2 * T);
        double wr = Math.Max(2, R * 0.45);
        dc.DrawRoundedRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), 1),
            new Rect(well.X - 1, well.Y - 1, well.Width + 2, well.Height + 2), wr + 1, wr + 1);

        var clip = new RectangleGeometry(well, wr, wr);
        dc.PushClip(clip);
        if (Source != null)
        {
            double iw = Source.Width, ih = Source.Height;
            double scale = Math.Max(well.Width / iw, well.Height / ih);
            double dw = iw * scale, dh = ih * scale;
            dc.DrawImage(Source, new Rect(well.X + (well.Width - dw) / 2, well.Y + (well.Height - dh) / 2, dw, dh));
        }
        else DrawDefaultAvatar(dc, well);

        // glass sheen across the picture
        dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0x55, 255, 255, 255), Color.FromArgb(0x00, 255, 255, 255), 90), null,
            new Rect(well.X, well.Y, well.Width, well.Height * 0.42));
        dc.Pop();
    }

    private void DrawDefaultAvatar(DrawingContext dc, Rect r)
    {
        int hash = 17;
        foreach (var ch in (Nick ?? "").ToLowerInvariant()) hash = hash * 31 + ch;
        double hue = IsGroup ? 205 : Math.Abs(hash % 360);
        var top = FromHsv(hue, 0.35, 1.0);
        var bottom = FromHsv((hue + 25) % 360, 0.75, 0.78);
        dc.DrawRectangle(new LinearGradientBrush(top, bottom, 90), null, r);

        // soft light burst
        var burst = new RadialGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255))
        { Center = new Point(0.3, 0.25), GradientOrigin = new Point(0.3, 0.25), RadiusX = 0.6, RadiusY = 0.6 };
        dc.DrawRectangle(burst, null, r);

        var person = new LinearGradientBrush(Color.FromArgb(0xF5, 255, 255, 255), Color.FromArgb(0xC8, 235, 244, 255), 90);
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0, 40, 80)), Math.Max(0.6, r.Width / 90));

        void DrawPerson(double cx, double scale, double alpha)
        {
            double w = r.Width * scale;
            double headR = w * 0.19;
            double headY = r.Y + r.Height * 0.40;
            var geo = new GeometryGroup();
            geo.Children.Add(new EllipseGeometry(new Point(cx, headY), headR, headR * 1.08));
            var body = new StreamGeometry();
            using (var ctx = body.Open())
            {
                double sy = headY + headR * 1.25, bw = w * 0.42;
                ctx.BeginFigure(new Point(cx - bw, r.Bottom + 2), true, true);
                ctx.BezierTo(new Point(cx - bw, sy + headR * 0.2), new Point(cx - bw * 0.5, sy), new Point(cx, sy), true, true);
                ctx.BezierTo(new Point(cx + bw * 0.5, sy), new Point(cx + bw, sy + headR * 0.2), new Point(cx + bw, r.Bottom + 2), true, true);
            }
            geo.Children.Add(body);
            dc.PushOpacity(alpha);
            dc.DrawGeometry(person, outline, geo);
            dc.Pop();
        }

        if (IsGroup)
        {
            DrawPerson(r.X + r.Width * 0.33, 0.8, 0.75);
            DrawPerson(r.X + r.Width * 0.67, 0.8, 0.75);
            DrawPerson(r.X + r.Width * 0.5, 0.95, 1);
        }
        else DrawPerson(r.X + r.Width / 2, 1, 1);
    }

    private static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x),
            < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x)
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
