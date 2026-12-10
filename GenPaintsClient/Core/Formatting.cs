using System.Text;

namespace GenPaintsClient.Core;

public sealed record FormattedRun(string Text, bool Bold, bool Italic, bool Underline, bool Strike, int Fg, int Bg);

// mirc formatting codes (^B bold, ^C colours etc). people still use these
public static class Formatting
{
    public static readonly string[] MircColors =
    {
        "#FFFFFF", "#000000", "#00007F", "#009300", "#FF0000", "#7F0000", "#9C009C", "#FC7F00",
        "#FFFF00", "#00FC00", "#009393", "#00FFFF", "#0000FC", "#FF00FF", "#7F7F7F", "#D2D2D2"
    };

    public static string Strip(string s) => string.Concat(Parse(s).Select(r => r.Text));

    public static List<FormattedRun> Parse(string s)
    {
        var runs = new List<FormattedRun>();
        var sb = new StringBuilder();
        bool b = false, i = false, u = false, st = false;
        int fg = -1, bg = -1;

        void Flush()
        {
            if (sb.Length == 0) return;
            runs.Add(new FormattedRun(sb.ToString(), b, i, u, st, fg, bg));
            sb.Clear();
        }

        for (int p = 0; p < s.Length; p++)
        {
            char c = s[p];
            switch (c)
            {
                case '\u0002': Flush(); b = !b; break;
                case '\u001D': Flush(); i = !i; break;
                case '\u001F': Flush(); u = !u; break;
                case '\u001E': Flush(); st = !st; break;
                case '\u0016': Flush(); (fg, bg) = (bg < 0 ? 0 : bg, fg < 0 ? 1 : fg); break;
                case '\u000F': Flush(); b = i = u = st = false; fg = bg = -1; break;
                case '\u0011': break;
                case '\u0003':
                {
                    Flush();
                    int ReadNum()
                    {
                        int n = 0, digits = 0;
                        while (digits < 2 && p + 1 < s.Length && char.IsAsciiDigit(s[p + 1])) { n = n * 10 + (s[++p] - '0'); digits++; }
                        return digits == 0 ? -1 : n;
                    }
                    int f = ReadNum();
                    if (f < 0) { fg = bg = -1; break; }
                    fg = f % 16;
                    if (p + 2 < s.Length && s[p + 1] == ',' && char.IsAsciiDigit(s[p + 2]))
                    {
                        p++;
                        int bgv = ReadNum();
                        if (bgv >= 0) bg = bgv % 16;
                    }
                    break;
                }
                case '\u0004': // hex colours. barely anything uses these so we just skip them
                    Flush();
                    while (p + 1 < s.Length && (char.IsAsciiHexDigit(s[p + 1]) || s[p + 1] == ',')) p++;
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
        Flush();
        return runs;
    }
}
