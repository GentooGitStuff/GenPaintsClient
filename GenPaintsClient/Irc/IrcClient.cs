using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace GenPaintsClient.Irc;

public sealed class IrcConnectOptions
{
    public string Host { get; set; } = "irc.libera.chat";
    public int Port { get; set; } = 6697;
    public bool UseSsl { get; set; } = true;
    public bool AcceptInvalidCertificates { get; set; }
    public string Nick { get; set; } = "AeroUser";
    public string UserName { get; set; } = "aerochat";
    public string RealName { get; set; } = "GenPaint's Client";
    public string ServerPassword { get; set; }
    public string AccountPassword { get; set; }   // tries SASL first, if the server doesnt do sasl we just /msg nickserv
}

// the actual socket side of things. connecting, CAP/SASL login, ping/pong.
// events get posted back onto whatever thread called ConnectAsync (the ui thread) so the
// rest of the app doesnt have to care about threads
public sealed class IrcClient : IDisposable
{
    private static readonly string[] WantedCaps =
    {
        "multi-prefix", "away-notify", "extended-join", "message-tags", "server-time",
        "setname", "chghost", "account-notify", "sasl"
    };

    TcpClient _tcp;
    private Stream _stream;
    StreamWriter _writer;
    private CancellationTokenSource _cts;
    SynchronizationContext _ui;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    readonly HashSet<string> _availableCaps = new(StringComparer.OrdinalIgnoreCase);
    private IrcConnectOptions _opts;
    bool _saslInProgress;
    private int _nickAttempt;

    public event Action Registered;
    public event Action<string> Disconnected;
    public event Action<IrcMessage> MessageReceived;
    public event Action<string> Log;

    public string Nick { get; private set; }
    public bool IsConnected { get; private set; }
    public bool IsRegistered { get; private set; }
    public bool SaslSucceeded { get; private set; }
    public HashSet<string> EnabledCaps { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string PrefixModes { get; private set; } = "qaohv";
    public string PrefixChars { get; private set; } = "~&@%+";
    public string ChanTypes { get; private set; } = "#&";
    public string NetworkName { get; private set; }
    public bool SupportsMonitor { get; private set; }
    public string ServerName { get; private set; }

    public bool IsChannel(string target) => !string.IsNullOrEmpty(target) && ChanTypes.Contains(target[0]);
    public bool HasCap(string cap) => EnabledCaps.Contains(cap);

    public async Task ConnectAsync(IrcConnectOptions opts)
    {
        _ui = SynchronizationContext.Current ?? new SynchronizationContext();
        _opts = opts;
        _cts = new CancellationTokenSource();
        Nick = opts.Nick;
        _nickAttempt = 0;
        EnabledCaps.Clear();
        _availableCaps.Clear();
        IsRegistered = false;
        SaslSucceeded = false;
        SupportsMonitor = false;

        _tcp = new TcpClient { NoDelay = true };
        RaiseLog($"Connecting to {opts.Host}:{opts.Port}{(opts.UseSsl ? " (SSL)" : "")}...");
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            await _tcp.ConnectAsync(opts.Host, opts.Port, timeout.Token);

        Stream s = _tcp.GetStream();
        if (opts.UseSsl)
        {
            var ssl = new SslStream(s, false, (_, _, _, errors) =>
                errors == SslPolicyErrors.None || opts.AcceptInvalidCertificates);
            await ssl.AuthenticateAsClientAsync(opts.Host);
            s = ssl;
        }
        _stream = s;
        _writer = new StreamWriter(s, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
        IsConnected = true;
        RaiseLog("Connected. Logging in...");

        _ = Task.Run(() => ReadLoop(_cts.Token));

        await SendAsync("CAP LS 302");
        if (!string.IsNullOrEmpty(opts.ServerPassword)) await SendAsync("PASS " + opts.ServerPassword);
        await SendAsync("NICK " + opts.Nick);
        await SendAsync($"USER {opts.UserName} 0 * :{opts.RealName}");
    }

    async Task ReadLoop(CancellationToken ct)
    {
        string reason = "Connection closed";
        try
        {
            using var reader = new StreamReader(_stream, new UTF8Encoding(false, false));
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                if (line.Length == 0) continue;
                var msg = IrcMessage.Parse(line);
                _ui.Post(_ => Handle(msg), null);
            }
        }
        catch (OperationCanceledException) { reason = "Signed out"; }
        catch (Exception ex) { reason = ex.Message; }

        IsConnected = false;
        IsRegistered = false;
        _ui.Post(_ => Disconnected?.Invoke(reason), null);
    }

    private void Handle(IrcMessage m)
    {
        switch (m.Command)
        {
            case "PING":
                Send("PONG :" + m.Trailing);
                return;

            case "CAP":
                HandleCap(m);
                return;

            case "AUTHENTICATE":
                if (m.P(0) == "+" && _saslInProgress)
                {
                    var payload = $"{_opts.Nick}\0{_opts.Nick}\0{_opts.AccountPassword}";
                    var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
                    // sasl wants it in 400 byte chunks. nobody has a password that long but whatever, spec is spec
                    for (int i = 0; i < b64.Length; i += 400)
                        Send("AUTHENTICATE " + b64.Substring(i, Math.Min(400, b64.Length - i)));
                    if (b64.Length % 400 == 0) Send("AUTHENTICATE +");
                }
                return;

            case "903": // SASL success
                SaslSucceeded = true; _saslInProgress = false;
                RaiseLog("Signed in to your account (SASL).");
                Send("CAP END");
                break;
            case "902": case "904": case "905": case "906": case "907":
                _saslInProgress = false;
                RaiseLog("Account sign-in failed: " + m.Trailing);
                Send("CAP END");
                break;

            case "001":
                Nick = m.P(0);
                IsRegistered = true;
                ServerName = m.Prefix;
                if (!SaslSucceeded && !string.IsNullOrEmpty(_opts.AccountPassword))
                    Send($"PRIVMSG NickServ :IDENTIFY {_opts.Nick} {_opts.AccountPassword}");
                MessageReceived?.Invoke(m);
                Registered?.Invoke();
                return;

            case "005":
                foreach (var tok in m.Params.Skip(1).Take(m.Params.Count - 2))
                {
                    if (tok.StartsWith("PREFIX=("))
                    {
                        int close = tok.IndexOf(')');
                        if (close > 8) { PrefixModes = tok[8..close]; PrefixChars = tok[(close + 1)..]; }
                    }
                    else if (tok.StartsWith("CHANTYPES=")) ChanTypes = tok[10..];
                    else if (tok.StartsWith("NETWORK=")) NetworkName = tok[8..];
                    else if (tok == "MONITOR" || tok.StartsWith("MONITOR=")) SupportsMonitor = true;
                }
                break;

            // nick taken? just stick an _ on the end and try again (then 2, 3...)
            case "432": case "433": case "436":
                if (!IsRegistered)
                {
                    _nickAttempt++;
                    Nick = _opts.Nick + (_nickAttempt == 1 ? "_" : _nickAttempt.ToString());
                    Send("NICK " + Nick);
                }
                break;

            case "NICK":
                if (string.Equals(m.Nick, Nick, StringComparison.OrdinalIgnoreCase)) Nick = m.P(0);
                break;
        }
        MessageReceived?.Invoke(m);
    }

    void HandleCap(IrcMessage m)
    {
        var sub = m.P(1).ToUpperInvariant();
        switch (sub)
        {
            case "LS":
            {
                bool more = m.Params.Count > 3 && m.P(2) == "*";
                foreach (var c in m.Trailing.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = c.IndexOf('=');
                    _availableCaps.Add(eq < 0 ? c : c[..eq]);
                }
                if (more) return;
                var req = WantedCaps.Where(_availableCaps.Contains)
                                    .Where(c => c != "sasl" || !string.IsNullOrEmpty(_opts.AccountPassword))
                                    .ToList();
                if (req.Count == 0) Send("CAP END");
                else Send("CAP REQ :" + string.Join(' ', req));
                break;
            }
            case "ACK":
                foreach (var c in m.Trailing.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (c.StartsWith('-')) EnabledCaps.Remove(c[1..]);
                    else EnabledCaps.Add(c);
                }
                if (EnabledCaps.Contains("sasl") && !string.IsNullOrEmpty(_opts.AccountPassword) && !SaslSucceeded)
                {
                    _saslInProgress = true;
                    Send("AUTHENTICATE PLAIN");
                }
                else Send("CAP END");
                break;
            case "NAK":
                Send("CAP END");
                break;
            case "NEW":
            case "DEL":
                break;
        }
    }

    public void Send(string line) => _ = SendAsync(line);

    public async Task SendAsync(string line)
    {
        if (_writer == null || !IsConnected) return;
        line = line.Replace("\r", "").Replace("\n", " ");
        await _writeLock.WaitAsync();
        try { await _writer.WriteLineAsync(line); }
        catch (Exception ex) { RaiseLog("Send failed: " + ex.Message); } // socket died mid-write, read loop will notice
        finally { _writeLock.Release(); }
    }

    // irc lines max out at 512 bytes so long messages get chopped up. counts bytes not chars because utf8
    public void SendPrivmsg(string target, string text, string command = "PRIVMSG")
    {
        int max = 400 - Encoding.UTF8.GetByteCount(target);
        foreach (var chunk in SplitUtf8(text, Math.Max(max, 60)))
            Send($"{command} {target} :{chunk}");
    }

    private static IEnumerable<string> SplitUtf8(string text, int maxBytes)
    {
        var sb = new StringBuilder();
        int bytes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            int len = rune.Utf8SequenceLength;
            if (bytes + len > maxBytes) { yield return sb.ToString(); sb.Clear(); bytes = 0; }
            sb.Append(rune.ToString());
            bytes += len;
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    public async Task QuitAsync(string message = "GenPaint's Client")
    {
        if (IsConnected) await SendAsync("QUIT :" + message);
        await Task.Delay(250); // give the QUIT a sec to actually go out before we yank the socket
        Dispose();
    }

    void RaiseLog(string s)
    {
        if (_ui == null) Log?.Invoke(s);
        else _ui.Post(_ => Log?.Invoke(s), null);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _stream?.Dispose();
        _tcp?.Dispose();
        IsConnected = false;
    }
}
