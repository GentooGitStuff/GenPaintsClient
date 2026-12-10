using System.Text;

namespace GenPaintsClient.Irc;

// one line from the server, split into tags / prefix / command / params
public sealed class IrcMessage
{
    public Dictionary<string, string> Tags { get; } = new(StringComparer.Ordinal);
    public string Prefix { get; private set; }
    public string Command { get; private set; } = "";
    public List<string> Params { get; } = new();

    public string Nick => Prefix == null ? null : (Prefix.IndexOf('!') is var i and >= 0 ? Prefix[..i] : Prefix);
    public string Host => Prefix != null && Prefix.IndexOf('@') is var i and >= 0 ? Prefix[(i + 1)..] : null;
    public string Trailing => Params.Count > 0 ? Params[^1] : "";
    public string P(int i) => i < Params.Count ? Params[i] : "";

    public DateTime Time
    {
        get
        {
            if (Tags.TryGetValue("time", out var t) && DateTime.TryParse(t, null,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
                return dt.ToLocalTime();
            return DateTime.Now;
        }
    }

    public static IrcMessage Parse(string line)
    {
        var m = new IrcMessage();
        int pos = 0;
        line = line.TrimEnd('\r', '\n');

        if (line.StartsWith('@'))
        {
            int sp = line.IndexOf(' ');
            if (sp < 0) sp = line.Length;
            foreach (var tag in line[1..sp].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = tag.IndexOf('=');
                if (eq < 0) m.Tags[tag] = "";
                else m.Tags[tag[..eq]] = UnescapeTag(tag[(eq + 1)..]);
            }
            pos = sp + 1;
        }
        while (pos < line.Length && line[pos] == ' ') pos++;

        if (pos < line.Length && line[pos] == ':')
        {
            int sp = line.IndexOf(' ', pos);
            if (sp < 0) sp = line.Length;
            m.Prefix = line[(pos + 1)..sp];
            pos = sp + 1;
        }
        while (pos < line.Length && line[pos] == ' ') pos++;

        int cs = line.IndexOf(' ', pos);
        if (cs < 0) { m.Command = line[pos..].ToUpperInvariant(); return m; }
        m.Command = line[pos..cs].ToUpperInvariant();
        pos = cs + 1;

        while (pos < line.Length)
        {
            while (pos < line.Length && line[pos] == ' ') pos++;
            if (pos >= line.Length) break;
            if (line[pos] == ':') { m.Params.Add(line[(pos + 1)..]); break; }
            int sp = line.IndexOf(' ', pos);
            if (sp < 0) { m.Params.Add(line[pos..]); break; }
            m.Params.Add(line[pos..sp]);
            pos = sp + 1;
        }
        return m;
    }

    private static string UnescapeTag(string v)
    {
        if (!v.Contains('\\')) return v;
        var sb = new StringBuilder(v.Length);
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] != '\\' || i == v.Length - 1) { if (v[i] != '\\') sb.Append(v[i]); continue; }
            char c = v[++i];
            sb.Append(c switch { ':' => ';', 's' => ' ', 'r' => '\r', 'n' => '\n', _ => c });
        }
        return sb.ToString();
    }
}
