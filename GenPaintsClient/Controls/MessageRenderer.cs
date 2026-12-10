using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using GenPaintsClient.Core;

namespace GenPaintsClient.Controls;

// does the "bob says:" formatting. consecutive messages from the same person get grouped under one header
public static partial class MessageRenderer
{
    private static readonly Brush HeaderBrush = Frozen(Color.FromRgb(0x6A, 0x6A, 0x6A));
    private static readonly Brush SystemBrush = Frozen(Color.FromRgb(0x80, 0x80, 0x80));
    private static readonly Brush ActionBrush = Frozen(Color.FromRgb(0x7A, 0x3E, 0x9D));
    private static readonly Brush NoticeBrush = Frozen(Color.FromRgb(0x8A, 0x5A, 0x00));
    private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private static readonly Brush TopicBrush = Frozen(Color.FromRgb(0x2B, 0x6E, 0x2B));
    private static readonly Brush HighlightBrush = Frozen(Color.FromRgb(0xFF, 0xF4, 0xCC));
    private static readonly Brush NudgeLine = Frozen(Color.FromRgb(0xD5, 0xDF, 0xEA));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    [GeneratedRegex(@"(https?://[^\s<>""]+|www\.[^\s<>""]+)", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public static void Append(FlowDocument doc, ChatLine line, ref string lastSender, bool timestamps)
    {
        string stamp = timestamps ? $"({line.Time:t}) " : "";
        switch (line.Kind)
        {
            case LineKind.Message:
            {
                if (!string.Equals(lastSender, line.Sender, StringComparison.Ordinal))
                {
                    var head = new Paragraph { Margin = new Thickness(0, doc.Blocks.Count == 0 ? 0 : 6, 0, 0), Foreground = HeaderBrush };
                    if (stamp.Length > 0) head.Inlines.Add(new Run(stamp));
                    head.Inlines.Add(new Run(line.Sender + " says:"));
                    doc.Blocks.Add(head);
                    lastSender = line.Sender;
                }
                var p = new Paragraph { Margin = new Thickness(10, 1, 0, 0) };
                if (line.IsHighlight) p.Background = HighlightBrush;
                AddFormatted(p.Inlines, line.Text);
                doc.Blocks.Add(p);
                return;
            }
            case LineKind.Action:
            {
                var p = new Paragraph { Margin = new Thickness(0, 6, 0, 0), Foreground = ActionBrush, FontStyle = FontStyles.Italic };
                if (line.IsHighlight) p.Background = HighlightBrush;
                p.Inlines.Add(new Run($"{stamp}* {line.Sender} "));
                AddFormatted(p.Inlines, line.Text);
                doc.Blocks.Add(p);
                break;
            }
            case LineKind.Notice:
            {
                var p = new Paragraph { Margin = new Thickness(0, 6, 0, 0), Foreground = NoticeBrush };
                p.Inlines.Add(new Run(stamp + (line.Sender != null ? $"-{line.Sender}- " : "")) { FontWeight = FontWeights.SemiBold });
                AddFormatted(p.Inlines, line.Text);
                doc.Blocks.Add(p);
                break;
            }
            case LineKind.Nudge:
            {
                var p = new Paragraph
                {
                    Margin = new Thickness(0, 8, 0, 4), Padding = new Thickness(0, 4, 0, 4),
                    BorderBrush = NudgeLine, BorderThickness = new Thickness(0, 1, 0, 1),
                    Foreground = HeaderBrush, FontWeight = FontWeights.SemiBold
                };
                p.Inlines.Add(new Run(stamp + line.Text));
                doc.Blocks.Add(p);
                break;
            }
            default:
            {
                var brush = line.Kind switch { LineKind.Error => ErrorBrush, LineKind.Topic => TopicBrush, _ => SystemBrush };
                var p = new Paragraph { Margin = new Thickness(0, 5, 0, 0), Foreground = brush, FontSize = 11.5 };
                var bullet = line.Kind == LineKind.Error ? "⚠ " : "• ";
                p.Inlines.Add(new Run(stamp + bullet));
                if (line.Sender != null) p.Inlines.Add(new Run($"-{line.Sender}- ") { FontWeight = FontWeights.SemiBold });
                AddFormatted(p.Inlines, line.Text ?? "");
                doc.Blocks.Add(p);
                break;
            }
        }
        lastSender = null;
    }

    public static void AddFormatted(InlineCollection inlines, string text)
    {
        foreach (var run in Formatting.Parse(text))
        {
            int pos = 0;
            foreach (Match m in UrlRegex().Matches(run.Text))
            {
                if (m.Index > pos) AddEmoticonText(inlines, run, run.Text[pos..m.Index]);
                var url = m.Value.TrimEnd('.', ',', ')', '!', '?', ';', ':');
                var link = new Hyperlink(new Run(url)) { Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x66, 0xCC)), Cursor = System.Windows.Input.Cursors.Hand };
                var target = url.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "http://" + url : url;
                link.Click += (_, _) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                link.ToolTip = target;
                inlines.Add(link);
                pos = m.Index + url.Length;
            }
            if (pos < run.Text.Length) AddEmoticonText(inlines, run, run.Text[pos..]);
        }
    }

    private static void AddEmoticonText(InlineCollection inlines, FormattedRun fmt, string text)
    {
        foreach (var (part, emo) in Emoticons.Tokenize(text))
        {
            if (emo != null)
            {
                var img = new Image { Source = emo.Image, Width = 19, Height = 19, ToolTip = emo.ToolTip, Margin = new Thickness(0, 0, 0, -4) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                inlines.Add(new InlineUIContainer(img) { BaselineAlignment = BaselineAlignment.Center });
                continue;
            }
            var r = new Run(part);
            if (fmt.Bold) r.FontWeight = FontWeights.Bold;
            if (fmt.Italic) r.FontStyle = FontStyles.Italic;
            if (fmt.Underline) r.TextDecorations = TextDecorations.Underline;
            if (fmt.Strike) r.TextDecorations = TextDecorations.Strikethrough;
            if (fmt.Fg >= 0) r.Foreground = (Brush)new BrushConverter().ConvertFromString(Formatting.MircColors[fmt.Fg]);
            if (fmt.Bg >= 0) r.Background = (Brush)new BrushConverter().ConvertFromString(Formatting.MircColors[fmt.Bg]);
            inlines.Add(r);
        }
    }
}
