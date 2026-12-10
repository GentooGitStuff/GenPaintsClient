using System.Windows;
using System.Windows.Media;

namespace GenPaintsClient.Controls;

public sealed class Emoticon
{
    public string Name { get; init; }
    public string[] Codes { get; init; }
    public ImageSource Image { get; init; }
    public string Code => Codes[0];
    public string ToolTip => $"{Name}   {Code}";
}

// smileys drawn by hand in code. coordinates are on a 24x24 grid if you want to add more
public static class Emoticons
{
    public static IReadOnlyList<Emoticon> All { get; }
    private static readonly List<(string code, Emoticon emo)> _byCode;

    static Emoticons()
    {
        All = new List<Emoticon>
        {
            Make("Smile", new[] { ":)", ":-)" }, Face.Normal, Mouth.Smile),
            Make("Open-mouthed", new[] { ":D", ":-D", ":d" }, Face.Normal, Mouth.Grin),
            Make("Wink", new[] { ";)", ";-)" }, Face.Wink, Mouth.Smile),
            Make("Tongue out", new[] { ":P", ":-P", ":p" }, Face.Normal, Mouth.Tongue),
            Make("Surprised", new[] { ":O", ":-O", ":o" }, Face.Normal, Mouth.Oh),
            Make("Sad", new[] { ":(", ":-(" }, Face.Normal, Mouth.Sad),
            Make("Crying", new[] { ":'(" }, Face.Crying, Mouth.Sad),
            Make("Confused", new[] { ":S", ":-S", ":s" }, Face.Normal, Mouth.Wavy),
            Make("Embarrassed", new[] { ":$", ":-$" }, Face.Blush, Mouth.Flat),
            Make("Angry", new[] { ":@", ":-@" }, Face.Angry, Mouth.Sad),
            Make("Hot", new[] { "(H)", "(h)", "8-)" }, Face.Shades, Mouth.Smile),
            Make("Heart", new[] { "(L)", "(l)", "<3" }, Face.Heart, Mouth.None),
            Make("Star", new[] { "(*)" }, Face.Star, Mouth.None),
        };
        _byCode = All.SelectMany(e => e.Codes.Select(c => (c, e))).OrderByDescending(x => x.c.Length).ToList();
    }

    // chops a string up into normal text bits and smiley bits
    public static IEnumerable<(string text, Emoticon emo)> Tokenize(string s)
    {
        int start = 0, i = 0;
        while (i < s.Length)
        {
            Emoticon hit = null; string hitCode = null;
            foreach (var (code, emo) in _byCode)
            {
                if (string.CompareOrdinal(s, i, code, 0, code.Length) != 0) continue;
                // without this "re:Sorry" turns into a confused face. msn did this too and it was so annoying
                int end = i + code.Length;
                if (char.IsLetter(code[^1]) && end < s.Length && char.IsLetterOrDigit(s[end])) continue;
                if (code[0] == ':' && i > 0 && char.IsLetterOrDigit(s[i - 1]) && char.IsLetter(code[^1])) continue;
                hit = emo; hitCode = code; break;
            }
            if (hit == null) { i++; continue; }
            if (i > start) yield return (s[start..i], null);
            yield return (hitCode, hit);
            i += hitCode.Length;
            start = i;
        }
        if (start < s.Length) yield return (s[start..], null);
    }

    private enum Face { Normal, Wink, Crying, Blush, Angry, Shades, Heart, Star }
    private enum Mouth { None, Smile, Grin, Tongue, Oh, Sad, Wavy, Flat }

    private static readonly Color Ink = Color.FromRgb(0x4A, 0x2C, 0x06);

    private static Emoticon Make(string name, string[] codes, Face face, Mouth mouth)
    {
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
            if (face == Face.Heart) DrawHeart(dc);
            else if (face == Face.Star) DrawStar(dc);
            else DrawFace(dc, face, mouth);
        }
        g.Freeze();
        var img = new DrawingImage(g);
        img.Freeze();
        return new Emoticon { Name = name, Codes = codes, Image = img };
    }

    private static Brush Radial(Color a, Color b, Color c)
    {
        var br = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.38, 0.3), Center = new Point(0.45, 0.4), RadiusX = 0.65, RadiusY = 0.65,
            GradientStops = { new GradientStop(a, 0), new GradientStop(b, 0.6), new GradientStop(c, 1) }
        };
        br.Freeze();
        return br;
    }

    private static void DrawFace(DrawingContext dc, Face face, Mouth mouth)
    {
        var ink = new SolidColorBrush(Ink);
        var inkPen = new Pen(ink, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var center = new Point(12, 12);

        Brush fill = face == Face.Angry
            ? Radial(Color.FromRgb(0xFF, 0xC4, 0xB4), Color.FromRgb(0xF2, 0x55, 0x3A), Color.FromRgb(0xB8, 0x1E, 0x0E))
            : Radial(Color.FromRgb(0xFF, 0xFA, 0xC0), Color.FromRgb(0xFF, 0xD3, 0x2A), Color.FromRgb(0xE3, 0x96, 0x00));
        dc.DrawEllipse(fill, new Pen(new SolidColorBrush(face == Face.Angry ? Color.FromRgb(0x8E, 0x14, 0x0A) : Color.FromRgb(0xB0, 0x70, 0x00)), 1), center, 10.5, 10.5);

        // eyes
        switch (face)
        {
            case Face.Wink:
                dc.DrawEllipse(ink, null, new Point(15.5, 9.8), 1.4, 2.2);
                dc.DrawGeometry(null, inkPen, Geometry.Parse("M6.8,10.4 Q8.5,8.6 10.2,10.4"));
                break;
            case Face.Shades:
                var glass = new LinearGradientBrush(Color.FromRgb(0x50, 0x60, 0x70), Color.FromRgb(0x10, 0x14, 0x1A), 90);
                dc.DrawGeometry(glass, new Pen(Brushes.Black, 0.8), Geometry.Parse("M4.5,8 H11 V10.5 Q11,13 8,13 Q4.8,13 4.5,10.5Z M13,8 H19.5 V10.5 Q19.2,13 16,13 Q13,13 13,10.5Z"));
                dc.DrawLine(new Pen(Brushes.Black, 1.2), new Point(11, 8.7), new Point(13, 8.7));
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), 0.9), new Point(5.8, 9), new Point(7.6, 9));
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), 0.9), new Point(14.3, 9), new Point(16.1, 9));
                break;
            case Face.Angry:
                dc.DrawEllipse(ink, null, new Point(8.5, 10.6), 1.3, 1.8);
                dc.DrawEllipse(ink, null, new Point(15.5, 10.6), 1.3, 1.8);
                dc.DrawLine(inkPen, new Point(6, 6.8), new Point(10.5, 8.6));
                dc.DrawLine(inkPen, new Point(18, 6.8), new Point(13.5, 8.6));
                break;
            default:
                dc.DrawEllipse(ink, null, new Point(8.5, 9.8), 1.4, 2.2);
                dc.DrawEllipse(ink, null, new Point(15.5, 9.8), 1.4, 2.2);
                dc.DrawEllipse(Brushes.White, null, new Point(8.9, 9.0), 0.5, 0.6);
                dc.DrawEllipse(Brushes.White, null, new Point(15.9, 9.0), 0.5, 0.6);
                break;
        }

        if (face == Face.Blush)
        {
            var blush = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0x50, 0x50));
            dc.DrawEllipse(blush, null, new Point(6, 14), 2.4, 1.5);
            dc.DrawEllipse(blush, null, new Point(18, 14), 2.4, 1.5);
        }

        switch (mouth)
        {
            case Mouth.Smile: dc.DrawGeometry(null, inkPen, Geometry.Parse("M7,14.3 Q12,19.2 17,14.3")); break;
            case Mouth.Sad: dc.DrawGeometry(null, inkPen, Geometry.Parse("M7.8,17.8 Q12,13.6 16.2,17.8")); break;
            case Mouth.Flat: dc.DrawLine(inkPen, new Point(9.5, 16.5), new Point(14.5, 16.5)); break;
            case Mouth.Wavy: dc.DrawGeometry(null, inkPen, Geometry.Parse("M7.5,16.3 Q9.3,14.3 11,16.3 Q12.7,18.3 14.4,16.3 Q15.6,15 16.6,16")); break;
            case Mouth.Oh: dc.DrawEllipse(ink, null, new Point(12, 16.3), 2.3, 2.8); break;
            case Mouth.Grin:
                dc.DrawGeometry(Brushes.White, new Pen(ink, 1.2), Geometry.Parse("M6.5,13.6 H17.5 Q17,19.8 12,19.8 Q7,19.8 6.5,13.6Z"));
                dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xE8, 0x5A, 0x5A)), null, Geometry.Parse("M9,18.6 Q12,16.4 15,18.6 Q13.5,19.6 12,19.6 Q10.5,19.6 9,18.6Z"));
                break;
            case Mouth.Tongue:
                dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xF0, 0x60, 0x70)), new Pen(new SolidColorBrush(Color.FromRgb(0xA0, 0x20, 0x30)), 0.8),
                    Geometry.Parse("M11,15.2 H16 V17.5 Q16,20.2 13.5,20.2 Q11,20.2 11,17.5Z"));
                dc.DrawLine(inkPen, new Point(7.5, 15.2), new Point(16.8, 15.2));
                break;
        }

        if (face == Face.Crying)
        {
            var tear = new LinearGradientBrush(Color.FromRgb(0xC8, 0xEC, 0xFF), Color.FromRgb(0x2A, 0x8C, 0xE0), 90);
            dc.DrawGeometry(tear, new Pen(new SolidColorBrush(Color.FromRgb(0x10, 0x5A, 0xA8)), 0.6), Geometry.Parse("M7.6,12 Q5.6,15.4 6.2,16.4 Q7.6,18 9,16.4 Q9.6,15.4 7.6,12Z"));
        }

        // gloss
        var gloss = new LinearGradientBrush(Color.FromArgb(0xC8, 255, 255, 255), Color.FromArgb(0x00, 255, 255, 255), 90);
        dc.DrawEllipse(gloss, null, new Point(12, 6.2), 6.8, 4.2);
    }

    private static void DrawHeart(DrawingContext dc)
    {
        var fill = Radial(Color.FromRgb(0xFF, 0xA8, 0xB4), Color.FromRgb(0xE8, 0x1E, 0x3C), Color.FromRgb(0x9A, 0x08, 0x1E));
        dc.DrawGeometry(fill, new Pen(new SolidColorBrush(Color.FromRgb(0x7A, 0x04, 0x14)), 1),
            Geometry.Parse("M12,21 C4,15 1.5,11 1.5,7.6 C1.5,4.4 4,2.2 6.8,2.2 C9,2.2 10.8,3.4 12,5.4 C13.2,3.4 15,2.2 17.2,2.2 C20,2.2 22.5,4.4 22.5,7.6 C22.5,11 20,15 12,21Z"));
        dc.DrawEllipse(new LinearGradientBrush(Color.FromArgb(0xD0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90), null, new Point(7, 6), 3.4, 2.2);
    }

    private static void DrawStar(DrawingContext dc)
    {
        var fill = Radial(Color.FromRgb(0xFF, 0xFB, 0xC8), Color.FromRgb(0xFF, 0xCC, 0x1A), Color.FromRgb(0xE0, 0x88, 0x00));
        var pts = new List<Point>();
        for (int k = 0; k < 10; k++)
        {
            double a = -Math.PI / 2 + k * Math.PI / 5;
            double r = k % 2 == 0 ? 11 : 4.8;
            pts.Add(new Point(12 + r * Math.Cos(a), 12.6 + r * Math.Sin(a)));
        }
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(pts[0], true, true);
            ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
        }
        dc.DrawGeometry(fill, new Pen(new SolidColorBrush(Color.FromRgb(0xB0, 0x6A, 0x00)), 1) { LineJoin = PenLineJoin.Round }, geo);
        dc.DrawEllipse(new LinearGradientBrush(Color.FromArgb(0xB0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90), null, new Point(12, 8.5), 3.6, 2.6);
    }
}
