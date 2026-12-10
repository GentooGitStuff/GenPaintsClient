using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GenPaintsClient.Irc;

namespace GenPaintsClient.Core;

// basically the whole app lives in here. takes the raw irc stuff from IrcClient and turns
// it into contacts/groups/conversations the windows can bind to.
// its huge, i know. i'll split it up someday (probably not)
public sealed class Session : Observable
{
    // irc doesnt have nudges obviously. so we send a /me with this text and if the other
    // person is on GenPaint's Client too their window shakes. everyone else just sees the /me
    public const string NudgeAction = "has just sent a nudge!";

    public static Session Current { get; } = new();

    private IrcClient _irc;
    string _myNick = "", _personalMessage = "", _signInState = "", _footerText = "";
    private UserStatus _myStatus = UserStatus.Available;
    bool _isSignedIn, _isSigningIn, _userSignedOut;
    private ImageSource _myPicture;
    DateTime _registeredAt;
    private readonly DispatcherTimer _isonTimer;
    readonly Dictionary<string, Conversation> _conversations = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _typingSent = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<string>> _whois = new(StringComparer.OrdinalIgnoreCase);

    public AppSettings Settings { get; } = AppSettings.Load();
    public ObservableCollection<ContactGroup> Groups { get; } = new();
    public ContactGroup Friends { get; } = new("Friends", GroupKind.Conversations);
    public Conversation Server { get; } = new("Server", false, true);
    public IrcClient Irc => _irc;

    public event Action<Conversation, bool> ConversationRequested;   // bool: bring to front
    public event Action<Conversation, ChatLine> Attention;           // new msg / someone said your name
    public event Action<Conversation, string> NudgeArrived;
    public event Action<string, string, string, Action> ToastRequested; // title, body, nick, onClick
    public event Action SignedIn;
    public event Action<string> SignedOut;
    public event Action<Conversation> ConversationClosed;

    private Session()
    {
        Groups.Add(Friends);
        foreach (var f in Settings.Friends.Distinct(StringComparer.OrdinalIgnoreCase))
            Friends.InsertSorted(new Contact(f, Friends) { IsOnline = false }, "");
        Sounds.Enabled = Settings.PlaySounds;
        _personalMessage = Settings.PersonalMessage ?? "";
        _myStatus = Settings.Status == UserStatus.Offline ? UserStatus.Available : Settings.Status;
        LoadPicture(Settings.DisplayPicturePath);

        _isonTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _isonTimer.Tick += (_, _) => PollIson();
    }

    // ---------- me ----------

    public string MyNick { get => _myNick; private set => Set(ref _myNick, value); }
    public bool IsSignedIn { get => _isSignedIn; private set => Set(ref _isSignedIn, value); }
    public bool IsSigningIn { get => _isSigningIn; private set => Set(ref _isSigningIn, value); }
    public string SignInState { get => _signInState; private set => Set(ref _signInState, value); }
    public string FooterText { get => _footerText; private set => Set(ref _footerText, value); }
    public ImageSource MyPicture { get => _myPicture; private set => Set(ref _myPicture, value); }

    public UserStatus MyStatus
    {
        get => _myStatus;
        set
        {
            if (!Set(ref _myStatus, value)) return;
            Raise(nameof(MyStatusText));
            Settings.Status = value;
            Settings.Save();
            if (_irc?.IsRegistered == true) SendAway();
        }
    }
    public string MyStatusText => $"({StatusText.Of(MyStatus)})";

    public string PersonalMessage
    {
        get => _personalMessage;
        set
        {
            value ??= "";
            if (!Set(ref _personalMessage, value)) return;
            Settings.PersonalMessage = value;
            Settings.Save();
            if (_irc?.IsRegistered == true && _irc.HasCap("setname") && value.Length > 0)
                _irc.Send("SETNAME :" + value);
        }
    }

    public void SetPicture(string path)
    {
        Settings.DisplayPicturePath = path;
        Settings.Save();
        LoadPicture(path);
    }

    void LoadPicture(string path)
    {
        MyPicture = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // OnLoad so we dont keep the file locked
            bmp.DecodePixelWidth = 192;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            MyPicture = bmp;
        }
        catch
        {
            // picked something that isnt really an image. fall back to the default guy
        }
    }

    void SendAway()
    {
        switch (MyStatus)
        {
            case UserStatus.Available: _irc.Send("AWAY"); break;
            case UserStatus.Busy: _irc.Send("AWAY :Busy"); break;
            case UserStatus.BeRightBack: _irc.Send("AWAY :Be right back"); break;
            case UserStatus.Away: _irc.Send("AWAY :Away"); break;
        }
    }

    // ---------- sign in/out ----------

    public async Task SignInAsync(string nick, string password)
    {
        if (IsSigningIn || IsSignedIn) return;
        _userSignedOut = false;
        IsSigningIn = true;
        SignInState = "Signing in...";
        MyNick = nick;

        _irc?.Dispose();
        _irc = new IrcClient();
        _irc.Registered += OnRegistered;
        _irc.Disconnected += OnDisconnected;
        _irc.MessageReceived += OnMessage;
        _irc.Log += s => { SignInState = s; AddServer(LineKind.System, s); };

        try
        {
            await _irc.ConnectAsync(new IrcConnectOptions
            {
                Host = Settings.Server.Trim(),
                Port = Settings.Port,
                UseSsl = Settings.UseSsl,
                AcceptInvalidCertificates = Settings.AcceptInvalidCertificates,
                Nick = nick,
                UserName = new string(nick.Where(char.IsLetterOrDigit).Take(10).ToArray()) is { Length: > 0 } u ? u.ToLowerInvariant() : "aerochat",
                RealName = string.IsNullOrWhiteSpace(PersonalMessage) ? "GenPaint's Client" : PersonalMessage,
                AccountPassword = password
            });
        }
        catch (Exception ex)
        {
            IsSigningIn = false;
            SignInState = "";
            _irc.Dispose();
            SignedOut?.Invoke(_userSignedOut ? null : "We couldn't sign you in. " + ex.Message);
        }
    }

    public async Task SignOutAsync()
    {
        _userSignedOut = true;
        _isonTimer.Stop();
        if (_irc != null) await _irc.QuitAsync("Signed out of GenPaint's Client");
    }

    private void OnRegistered()
    {
        _registeredAt = DateTime.Now;
        IsSigningIn = false;
        IsSignedIn = true;
        MyNick = _irc.Nick;
        FooterText = "Connected to " + (_irc.NetworkName ?? _irc.ServerName ?? Settings.Server);
        if (MyStatus != UserStatus.Available) SendAway();

        foreach (var ch in (Settings.AutoJoin ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            _irc.Send("JOIN " + (_irc.IsChannel(ch) ? ch : "#" + ch));

        StartWatchingFriends();
        Sounds.Online();
        SignedIn?.Invoke();
    }

    void OnDisconnected(string reason)
    {
        bool wasSignedIn = IsSignedIn;
        IsSignedIn = false;
        IsSigningIn = false;
        SignInState = "";
        _isonTimer.Stop();
        foreach (var g in Groups.Where(g => g.IsChannel).ToList()) Groups.Remove(g);
        foreach (var c in Friends.Contacts) c.IsOnline = false;
        foreach (var conv in _conversations.Values)
        {
            conv.IsJoined = false;
            conv.Add(new ChatLine { Kind = LineKind.Error, Text = "You have been signed out. Messages can't be sent until you sign in again." });
        }
        AddServer(LineKind.Error, "Disconnected: " + reason);
        SignedOut?.Invoke(_userSignedOut ? null : (wasSignedIn ? "You've been signed out: " : "We couldn't sign you in: ") + reason);
    }

    // ---------- friends list ----------
    // uses MONITOR if the server has it, otherwise falls back to spamming ISON every minute

    public void AddFriend(string nick)
    {
        if (Friends.Find(nick) != null) return;
        var c = new Contact(nick, Friends) { IsOnline = IsNickVisible(nick) };
        Friends.InsertSorted(c, "");
        if (!Settings.Friends.Contains(nick, StringComparer.OrdinalIgnoreCase)) { Settings.Friends.Add(nick); Settings.Save(); }
        if (_irc?.IsRegistered == true)
        {
            if (_irc.SupportsMonitor) _irc.Send("MONITOR + " + nick);
            else _irc.Send("ISON " + nick);
        }
    }

    public void RemoveFriend(Contact c)
    {
        Friends.Contacts.Remove(c);
        Settings.Friends.RemoveAll(f => string.Equals(f, c.Nick, StringComparison.OrdinalIgnoreCase));
        Settings.Save();
        if (_irc?.IsRegistered == true && _irc.SupportsMonitor) _irc.Send("MONITOR - " + c.Nick);
    }

    private void StartWatchingFriends()
    {
        var nicks = Friends.Contacts.Select(c => c.Nick).ToList();
        if (nicks.Count == 0 && _irc.SupportsMonitor) return;
        if (_irc.SupportsMonitor)
        {
            foreach (var batch in nicks.Chunk(20)) _irc.Send("MONITOR + " + string.Join(',', batch));
        }
        else
        {
            PollIson();
            _isonTimer.Start();
        }
    }

    void PollIson()
    {
        if (_irc?.IsRegistered != true || Friends.Contacts.Count == 0) return;
        foreach (var batch in Friends.Contacts.Select(c => c.Nick).Chunk(15))
            _irc.Send("ISON " + string.Join(' ', batch));
    }

    private void SetFriendOnline(string nick, bool online)
    {
        var f = Friends.Find(nick);
        if (f == null || f.IsOnline == online) return;
        f.IsOnline = online;
        Friends.RaiseCounts();
        // right after signing in MONITOR tells us about everyone at once, dont want 20 popups
        bool initialSync = (DateTime.Now - _registeredAt).TotalSeconds < 8;
        if (online && !initialSync && Settings.ShowJoinToasts)
        {
            Sounds.Online();
            ToastRequested?.Invoke(f.Nick, "has just signed in.", f.Nick, () => OpenPrivate(f.Nick, true));
        }
        if (_conversations.TryGetValue(nick, out var conv) && !conv.IsChannel)
            conv.Add(new ChatLine { Kind = LineKind.System, Text = $"{f.Nick} has {(online ? "signed in" : "signed out")}." });
    }

    bool IsNickVisible(string nick) => Groups.Where(g => g.IsChannel).Any(g => g.Find(nick) != null);

    // ---------- conversations ----------

    public Conversation GetConversation(string target, bool create = true)
    {
        if (_conversations.TryGetValue(target, out var c)) return c;
        if (!create) return null;
        bool isChan = _irc?.IsChannel(target) ?? target.StartsWith('#');
        c = new Conversation(target, isChan);
        _conversations[target] = c;
        if (!isChan) AddFriend(target);
        return c;
    }

    public IEnumerable<Conversation> AllConversations => _conversations.Values;

    public void OpenPrivate(string nick, bool activate)
    {
        if (string.Equals(nick, MyNick, StringComparison.OrdinalIgnoreCase)) return;
        ConversationRequested?.Invoke(GetConversation(nick), activate);
    }

    public void OpenChannel(string name)
    {
        var c = GetConversation(name, false);
        if (c != null) ConversationRequested?.Invoke(c, true);
        else JoinChannel(name);
    }

    public void OpenServer() => ConversationRequested?.Invoke(Server, true);

    public void JoinChannel(string name)
    {
        if (_irc?.IsRegistered != true || string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (!_irc.IsChannel(name)) name = "#" + name;
        _irc.Send("JOIN " + name);
    }

    public void LeaveChannel(Conversation c, string reason = "Leaving")
    {
        if (c.IsChannel && c.IsJoined && _irc?.IsRegistered == true) _irc.Send($"PART {c.Target} :{reason}");
    }

    // closing a channel window doesnt leave the channel, it stays in your list
    public void CloseConversation(Conversation c)
    {
        if (c.IsChannel && !c.IsJoined) _conversations.Remove(c.Target);
        ConversationClosed?.Invoke(c);
    }

    public void SendInput(Conversation c, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith('/') && !line.StartsWith("//")) RunCommand(c, line[1..]);
            else SendText(c, line.StartsWith("//") ? line[1..] : line);
        }
        _typingSent.Remove(c.Target);
    }

    private bool CheckOnline(Conversation c)
    {
        if (_irc?.IsRegistered == true) return true;
        c.Add(new ChatLine { Kind = LineKind.Error, Text = "You're not signed in, so this message wasn't sent." });
        return false;
    }

    void SendText(Conversation c, string text)
    {
        if (c.IsServer) { if (CheckOnline(c)) { _irc.Send(text); AddServer(LineKind.System, "→ " + text); } return; }
        if (!CheckOnline(c)) return;
        _irc.SendPrivmsg(c.Target, text);
        c.Add(new ChatLine { Kind = LineKind.Message, Sender = MyNick, Text = text, IsSelf = true });
    }

    public void SendNudge(Conversation c)
    {
        if (c.IsServer || !CheckOnline(c)) return;
        _irc.Send($"PRIVMSG {c.Target} :\u0001ACTION {NudgeAction}\u0001");
        c.Add(new ChatLine { Kind = LineKind.Nudge, Sender = MyNick, IsSelf = true, Text = "You have just sent a nudge." });
    }

    public void SendTyping(Conversation c, bool active)
    {
        if (c.IsServer || _irc?.IsRegistered != true || !_irc.HasCap("message-tags")) return;
        if (active)
        {
            if (_typingSent.TryGetValue(c.Target, out var last) && (DateTime.Now - last).TotalSeconds < 3) return;
            _typingSent[c.Target] = DateTime.Now;
            _irc.Send($"@+typing=active TAGMSG {c.Target}");
        }
        else if (_typingSent.Remove(c.Target))
        {
            _irc.Send($"@+typing=done TAGMSG {c.Target}");
        }
    }

    private void RunCommand(Conversation c, string cmdline)
    {
        var parts = cmdline.Split(' ', 2);
        var cmd = parts[0].ToLowerInvariant();
        var arg = parts.Length > 1 ? parts[1].Trim() : "";
        string Arg(int i) => arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(i) ?? "";
        string Rest(int i) => string.Join(' ', arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(i));

        if (cmd is "clear") { return; } // the chat window deals with this one
        if (!CheckOnline(c)) return;

        switch (cmd)
        {
            case "me":
                if (c.IsServer) return;
                _irc.Send($"PRIVMSG {c.Target} :\u0001ACTION {arg}\u0001");
                c.Add(new ChatLine { Kind = LineKind.Action, Sender = MyNick, Text = arg, IsSelf = true });
                break;
            case "join": case "j":
                foreach (var ch in arg.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)) JoinChannel(ch);
                break;
            case "part": case "leave":
                if (arg.Length > 0 && _irc.IsChannel(Arg(0))) _irc.Send($"PART {Arg(0)} :{Rest(1)}");
                else if (c.IsChannel) LeaveChannel(c, arg.Length > 0 ? arg : "Leaving");
                break;
            case "msg": case "query": case "q":
            {
                var target = Arg(0); var text = Rest(1);
                if (target.Length == 0) return;
                var conv = GetConversation(target);
                if (text.Length > 0) SendText(conv, text);
                ConversationRequested?.Invoke(conv, true);
                break;
            }
            case "notice":
                _irc.SendPrivmsg(Arg(0), Rest(1), "NOTICE");
                c.Add(new ChatLine { Kind = LineKind.Notice, Sender = MyNick, IsSelf = true, Text = $"→ {Arg(0)}: {Rest(1)}" });
                break;
            case "nick": _irc.Send("NICK " + Arg(0)); break;
            case "topic":
                if (c.IsChannel) _irc.Send(arg.Length > 0 ? $"TOPIC {c.Target} :{arg}" : $"TOPIC {c.Target}");
                break;
            case "whois": case "wi":
                _irc.Send("WHOIS " + (arg.Length > 0 ? Arg(0) : c.Target));
                break;
            case "away": MyStatus = arg.Length > 0 ? UserStatus.Away : MyStatus; if (arg.Length > 0) _irc.Send("AWAY :" + arg); break;
            case "back": MyStatus = UserStatus.Available; break;
            case "nudge": SendNudge(c); break;
            case "kick": if (c.IsChannel) _irc.Send($"KICK {c.Target} {Arg(0)} :{Rest(1)}"); break;
            case "op": if (c.IsChannel) _irc.Send($"MODE {c.Target} +o {Arg(0)}"); break;
            case "deop": if (c.IsChannel) _irc.Send($"MODE {c.Target} -o {Arg(0)}"); break;
            case "voice": if (c.IsChannel) _irc.Send($"MODE {c.Target} +v {Arg(0)}"); break;
            case "mode": _irc.Send("MODE " + (arg.Length > 0 ? arg : c.Target)); break;
            case "invite": if (c.IsChannel) _irc.Send($"INVITE {Arg(0)} {c.Target}"); break;
            case "quit": _ = SignOutAsync(); break;
            case "quote": case "raw": _irc.Send(arg); AddServer(LineKind.System, "→ " + arg); break;
            default:
                _irc.Send(cmd.ToUpperInvariant() + (arg.Length > 0 ? " " + arg : ""));
                break;
        }
    }

    // ---------- stuff coming in from the server ----------

    bool IsMe(string nick) => string.Equals(nick, _irc?.Nick, StringComparison.OrdinalIgnoreCase);
    private ContactGroup ChannelGroup(string chan) => Groups.FirstOrDefault(g => g.IsChannel && string.Equals(g.Name, chan, StringComparison.OrdinalIgnoreCase));
    string PrefixChars => _irc?.PrefixChars ?? "~&@%+";

    private void AddServer(LineKind kind, string text, string sender = null)
        => Server.Add(new ChatLine { Kind = kind, Text = text, Sender = sender });

    void OnMessage(IrcMessage m)
    {
        switch (m.Command)
        {
            case "PRIVMSG": OnPrivmsg(m, false); break;
            case "NOTICE": OnPrivmsg(m, true); break;
            case "TAGMSG": OnTagmsg(m); break;
            case "JOIN": OnJoin(m); break;
            case "PART": OnPart(m.Nick, m.P(0), m.Params.Count > 1 ? m.P(1) : null, null); break;
            case "KICK": OnPart(m.P(1), m.P(0), m.P(2), m.Nick); break;
            case "QUIT": OnQuit(m); break;
            case "NICK": OnNick(m); break;
            case "MODE": OnMode(m); break;
            case "TOPIC":
            {
                var conv = GetConversation(m.P(0), false);
                var g = ChannelGroup(m.P(0));
                if (g != null) g.Topic = m.P(1);
                if (conv != null)
                {
                    conv.Topic = m.P(1);
                    conv.Add(new ChatLine { Kind = LineKind.Topic, Text = $"{m.Nick} changed the topic to: {m.P(1)}" });
                }
                break;
            }
            case "AWAY":
                foreach (var c in AllContacts(m.Nick)) { c.AwayMessage = m.Params.Count > 0 ? m.P(0) : null; c.IsAway = m.Params.Count > 0; }
                break;
            case "SETNAME":
                foreach (var c in AllContacts(m.Nick)) c.RealName = m.P(0);
                break;
            case "INVITE":
                AddServer(LineKind.System, $"{m.Nick} invited you to {m.P(1)}");
                ToastRequested?.Invoke(m.Nick, $"has invited you to {m.P(1)}. Click to join.", m.Nick, () => JoinChannel(m.P(1)));
                Sounds.Message();
                break;
            case "ERROR":
                AddServer(LineKind.Error, m.Trailing);
                break;

            case "332": // topic on join
            {
                var g = ChannelGroup(m.P(1)); if (g != null) g.Topic = m.P(2);
                var conv = GetConversation(m.P(1), false);
                if (conv != null) { conv.Topic = m.P(2); conv.Add(new ChatLine { Kind = LineKind.Topic, Text = "Topic: " + m.P(2) }); }
                break;
            }
            case "333": case "366": case "315": case "305": case "306": case "329": break;
            case "353": OnNames(m); break;
            case "352": OnWho(m); break;
            case "303": // ISON
            {
                var online = new HashSet<string>(m.Trailing.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
                foreach (var f in Friends.Contacts.ToList()) SetFriendOnline(f.Nick, online.Contains(f.Nick) || IsNickVisible(f.Nick));
                break;
            }
            case "730": foreach (var t in m.Trailing.Split(',')) SetFriendOnline(t.Split('!')[0], true); break;
            case "731": foreach (var t in m.Trailing.Split(',')) SetFriendOnline(t.Split('!')[0], false); break;
            case "732": case "733": case "734": break;

            // whois replies come in a bunch of separate lines, collect them then dump them all at 318
            case "311": WhoisLine(m.P(1), $"{m.P(1)} is {m.P(2)}@{m.P(3)} ({m.Trailing})"); break;
            case "312": WhoisLine(m.P(1), $"Connected to {m.P(2)} ({m.Trailing})"); break;
            case "313": WhoisLine(m.P(1), m.Trailing); break;
            case "317":
                if (int.TryParse(m.P(2), out var idle)) WhoisLine(m.P(1), $"Idle for {TimeSpan.FromSeconds(idle):hh\\:mm\\:ss}");
                break;
            case "319": WhoisLine(m.P(1), "Channels: " + m.Trailing); break;
            case "330": WhoisLine(m.P(1), $"Signed in as {m.P(2)}"); break;
            case "671": WhoisLine(m.P(1), "Using a secure connection"); break;
            case "301":
                WhoisLine(m.P(1), "Away: " + m.Trailing);
                break;
            case "318": FlushWhois(m.P(1)); break;

            default:
                if (m.Command.Length == 3 && char.IsDigit(m.Command[0]))
                {
                    bool error = m.Command[0] is '4' or '5';
                    var text = string.Join(' ', m.Params.Skip(1));
                    AddServer(error ? LineKind.Error : LineKind.System, text);
                    if (error && m.Params.Count > 2)
                    {
                        var conv = GetConversation(m.P(1), false);
                        conv?.Add(new ChatLine { Kind = LineKind.Error, Text = m.Trailing });
                    }
                    if (m.Command == "376" || m.Command == "422") FooterText = "Connected to " + (_irc.NetworkName ?? Settings.Server);
                }
                else AddServer(LineKind.System, $"{m.Command} {string.Join(' ', m.Params)}");
                break;
        }
    }

    private void WhoisLine(string nick, string text)
    {
        if (!_whois.TryGetValue(nick, out var list)) _whois[nick] = list = new List<string>();
        list.Add(text);
    }

    void FlushWhois(string nick)
    {
        if (!_whois.Remove(nick, out var list)) return;
        var conv = GetConversation(nick, false) ?? Server;
        foreach (var l in list) conv.Add(new ChatLine { Kind = LineKind.System, Text = l });
        if (conv == Server) ConversationRequested?.Invoke(Server, true);
    }

    private IEnumerable<Contact> AllContacts(string nick)
        => Groups.Select(g => g.Find(nick)).Where(c => c != null).ToList();

    void OnPrivmsg(IrcMessage m, bool notice)
    {
        var from = m.Nick ?? "";
        var target = m.P(0);
        var text = m.P(1);
        bool fromServer = m.Prefix == null || !m.Prefix.Contains('!') || !_irc.IsRegistered;

        if (fromServer)
        {
            AddServer(LineKind.Notice, text, m.Nick);
            return;
        }

        // CTCP
        if (text.Length > 1 && text[0] == '\u0001')
        {
            var body = text.Trim('\u0001');
            var sp = body.IndexOf(' ');
            var ctcp = (sp < 0 ? body : body[..sp]).ToUpperInvariant();
            var ctcpArg = sp < 0 ? "" : body[(sp + 1)..];
            if (ctcp == "ACTION" && !notice)
            {
                DeliverAction(from, target, ctcpArg, m.Time);
                return;
            }
            if (!notice)
            {
                switch (ctcp)
                {
                    case "VERSION": _irc.Send($"NOTICE {from} :\u0001VERSION GenPaint's Client 1.0 (Windows)\u0001"); break;
                    case "PING": _irc.Send($"NOTICE {from} :\u0001PING {ctcpArg}\u0001"); break;
                    case "TIME": _irc.Send($"NOTICE {from} :\u0001TIME {DateTime.Now:R}\u0001"); break;
                }
                AddServer(LineKind.System, $"{from} requested CTCP {ctcp}");
            }
            else AddServer(LineKind.Notice, $"CTCP {ctcp} reply from {from}: {ctcpArg}");
            return;
        }

        bool toChannel = _irc.IsChannel(target) || (target.Length > 1 && PrefixChars.Contains(target[0]) && _irc.IsChannel(target[1..]));
        if (toChannel)
        {
            var chan = _irc.IsChannel(target) ? target : target[1..];
            var conv = GetConversation(chan);
            bool highlight = !notice && ContainsNick(text, MyNick);
            var line = new ChatLine { Kind = notice ? LineKind.Notice : LineKind.Message, Sender = from, Text = text, Time = m.Time, IsHighlight = highlight };
            conv.Add(line);
            if (highlight)
            {
                ToastRequested?.Invoke($"{from} in {chan}", Formatting.Strip(text), from, () => ConversationRequested?.Invoke(conv, true));
                Attention?.Invoke(conv, line);
            }
            return;
        }

        if (notice)
        {
            // nickserv/chanserv notices go to the server window, otherwise theyd open a pm window every time
            var existing = GetConversation(from, false);
            if (existing == null) { AddServer(LineKind.Notice, text, from); return; }
            existing.Add(new ChatLine { Kind = LineKind.Notice, Sender = from, Text = text, Time = m.Time });
            return;
        }

        var pm = GetConversation(from);
        var f = Friends.Find(from); if (f != null && !f.IsOnline) { f.IsOnline = true; Friends.RaiseCounts(); }
        var pline = new ChatLine { Kind = LineKind.Message, Sender = from, Text = text, Time = m.Time };
        pm.Add(pline);
        ConversationRequested?.Invoke(pm, false);
        Attention?.Invoke(pm, pline);
    }

    private void DeliverAction(string from, string target, string text, DateTime time)
    {
        bool isChan = _irc.IsChannel(target);
        var conv = GetConversation(isChan ? target : from);
        if (text.Contains("sent a nudge", StringComparison.OrdinalIgnoreCase))
        {
            var line = new ChatLine { Kind = LineKind.Nudge, Sender = from, Text = $"{from} has just sent you a nudge!", Time = time };
            conv.Add(line);
            ConversationRequested?.Invoke(conv, false);
            NudgeArrived?.Invoke(conv, from);
            return;
        }
        var l = new ChatLine { Kind = LineKind.Action, Sender = from, Text = text, Time = time, IsHighlight = ContainsNick(text, MyNick) };
        conv.Add(l);
        if (!isChan) { ConversationRequested?.Invoke(conv, false); Attention?.Invoke(conv, l); }
    }

    static bool ContainsNick(string text, string nick)
    {
        if (string.IsNullOrEmpty(nick)) return false;
        int i = 0;
        while ((i = text.IndexOf(nick, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool startOk = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
            int end = i + nick.Length;
            bool endOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (startOk && endOk) return true;
            i = end;
        }
        return false;
    }

    // "x is typing..." only works on servers with message-tags (ergo, some others). libera doesnt :(
    private void OnTagmsg(IrcMessage m)
    {
        if (!m.Tags.TryGetValue("+typing", out var state)) return;
        var target = _irc.IsChannel(m.P(0)) ? m.P(0) : m.Nick;
        var conv = GetConversation(target, false);
        conv?.SetTyping(m.Nick, state == "active" || state == "paused");
    }

    void OnJoin(IrcMessage m)
    {
        var chan = m.P(0);
        var nick = m.Nick;
        if (IsMe(nick))
        {
            var g = ChannelGroup(chan);
            if (g == null)
            {
                g = new ContactGroup(chan, GroupKind.Channel);
                Groups.Add(g);
            }
            g.Contacts.Clear();
            var conv = GetConversation(chan);
            conv.Members = g;
            conv.IsJoined = true;
            conv.Add(new ChatLine { Kind = LineKind.System, Text = $"You have joined {chan}." });
            _irc.Send("WHO " + chan);
            ConversationRequested?.Invoke(conv, true);
            return;
        }

        var grp = ChannelGroup(chan);
        if (grp == null) return;
        var c = grp.Find(nick);
        if (c == null) { c = new Contact(nick, grp); grp.InsertSorted(c, PrefixChars); }
        if (m.Params.Count >= 3) c.RealName = m.P(2);   // extended-join
        GetConversation(chan, false)?.Add(new ChatLine { Kind = LineKind.System, Text = $"{nick} has joined the conversation." });
        if (Friends.Find(nick) != null) SetFriendOnline(nick, true);
    }

    private void OnPart(string nick, string chan, string reason, string kicker)
    {
        var conv = GetConversation(chan, false);
        var g = ChannelGroup(chan);
        if (IsMe(nick))
        {
            if (g != null) Groups.Remove(g);
            if (conv != null)
            {
                conv.IsJoined = false;
                conv.Add(new ChatLine
                {
                    Kind = kicker != null ? LineKind.Error : LineKind.System,
                    Text = kicker != null ? $"You were removed from {chan} by {kicker}{(string.IsNullOrEmpty(reason) ? "" : $" ({reason})")}." : $"You have left {chan}."
                });
            }
            return;
        }
        var c = g?.Find(nick);
        if (c != null) g.Contacts.Remove(c);
        var why = string.IsNullOrEmpty(reason) ? "" : $" ({reason})";
        conv?.Add(new ChatLine
        {
            Kind = LineKind.System,
            Text = kicker != null ? $"{nick} was removed by {kicker}{why}." : $"{nick} has left the conversation{why}."
        });
    }

    void OnQuit(IrcMessage m)
    {
        var nick = m.Nick;
        foreach (var g in Groups.Where(g => g.IsChannel).ToList())
        {
            var c = g.Find(nick);
            if (c == null) continue;
            g.Contacts.Remove(c);
            GetConversation(g.Name, false)?.Add(new ChatLine { Kind = LineKind.System, Text = $"{nick} has signed out{(m.Trailing.Length > 0 ? $" ({m.Trailing})" : "")}." });
        }
        if (Friends.Find(nick) != null && !(_irc.SupportsMonitor)) SetFriendOnline(nick, false);
    }

    private void OnNick(IrcMessage m)
    {
        var oldNick = m.Nick;
        var newNick = m.P(0);
        if (IsMe(newNick) || string.Equals(oldNick, MyNick, StringComparison.OrdinalIgnoreCase))
            MyNick = newNick;

        foreach (var g in Groups.Where(g => g.IsChannel))
        {
            var c = g.Find(oldNick);
            if (c == null) continue;
            c.Nick = newNick;
            g.Resort(c, PrefixChars);
            GetConversation(g.Name, false)?.Add(new ChatLine { Kind = LineKind.System, Text = $"{oldNick} is now known as {newNick}." });
        }
        if (_conversations.Remove(oldNick, out var pm))
        {
            pm.Target = newNick;
            _conversations[newNick] = pm;
            pm.Add(new ChatLine { Kind = LineKind.System, Text = $"{oldNick} is now known as {newNick}." });
            AddFriend(newNick);
        }
    }

    void OnMode(IrcMessage m)
    {
        var target = m.P(0);
        if (!_irc.IsChannel(target)) return;
        var g = ChannelGroup(target);
        var modes = m.P(1);
        int argi = 2;
        bool adding = true;
        foreach (var ch in modes)
        {
            if (ch == '+') { adding = true; continue; }
            if (ch == '-') { adding = false; continue; }
            int pi = _irc.PrefixModes.IndexOf(ch);
            if (pi >= 0)
            {
                var nick = m.P(argi++);
                var c = g?.Find(nick);
                if (c != null && pi < _irc.PrefixChars.Length)
                {
                    var pc = _irc.PrefixChars[pi];
                    if (adding) c.PrefixSet.Add(pc); else c.PrefixSet.Remove(pc);
                    c.UpdatePrefix(PrefixChars);
                    g.Resort(c, PrefixChars);
                }
            }
            else if ("beIkfljL".Contains(ch) && (adding || "beIk".Contains(ch))) argi++; // these modes eat an argument too so skip over it. not 100% right for every ircd but close enough
        }
        GetConversation(target, false)?.Add(new ChatLine
        {
            Kind = LineKind.System,
            Text = $"{m.Nick} sets mode {string.Join(' ', m.Params.Skip(1))}"
        });
    }

    private void OnNames(IrcMessage m)
    {
        var g = ChannelGroup(m.P(2));
        if (g == null) return;
        foreach (var raw in m.Trailing.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int i = 0;
            while (i < raw.Length && PrefixChars.Contains(raw[i])) i++;
            var nick = raw[i..].Split('!')[0];
            var c = g.Find(nick);
            bool isNew = c == null;
            c ??= new Contact(nick, g);
            c.PrefixSet.Clear();
            foreach (var p in raw[..i]) c.PrefixSet.Add(p);
            c.UpdatePrefix(PrefixChars);
            if (isNew) g.InsertSorted(c, PrefixChars); else g.Resort(c, PrefixChars);
        }
        foreach (var f in Friends.Contacts.Where(f => !f.IsOnline && g.Find(f.Nick) != null).ToList())
            SetFriendOnline(f.Nick, true);
        ApplyFilter(_filter);
    }

    void OnWho(IrcMessage m)
    {
        // :server 352 me #chan user host server nick flags :hops realname
        var nick = m.P(5);
        var flags = m.P(6);
        var real = m.Trailing;
        int sp = real.IndexOf(' ');
        if (sp >= 0) real = real[(sp + 1)..];
        foreach (var c in AllContacts(nick))
        {
            c.IsAway = flags.StartsWith('G');
            if (c.IsAway && c.AwayMessage == null) c.AwayMessage = "Away";
            if (!string.IsNullOrWhiteSpace(real)) c.RealName = real;
        }
    }

    // ---------- search box ----------

    private string _filter = "";
    public void ApplyFilter(string text)
    {
        _filter = text?.Trim() ?? "";
        foreach (var g in Groups)
        {
            bool any = false;
            foreach (var c in g.Contacts)
            {
                c.IsVisible = _filter.Length == 0 || c.Nick.Contains(_filter, StringComparison.OrdinalIgnoreCase)
                              || (c.PersonalMessage?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false);
                any |= c.IsVisible;
            }
            g.IsVisible = _filter.Length == 0 || any || g.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase);
        }
    }
}
