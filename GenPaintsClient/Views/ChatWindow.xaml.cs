using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using GenPaintsClient.Controls;
using GenPaintsClient.Core;

namespace GenPaintsClient.Views;

public partial class ChatWindow : AeroWindow
{
    private readonly Session _s = Session.Current;
    readonly DispatcherTimer _typingTimer;
    private readonly List<string> _sent = new();
    int _historyIndex = -1;
    private string _lastSender;
    Contact _contact;
    private DateTime _lastKey;
    (string prefix, List<string> matches, int index, int start)? _tab;

    public Conversation Conversation { get; }

    public ChatWindow(Conversation conv)
    {
        InitializeComponent();
        Conversation = conv;

        EmoticonIcon.Source = Emoticons.All[0].Image;
        foreach (var emo in Emoticons.All)
        {
            var b = new Button
            {
                Style = (Style)FindResource("ToolButton"), Padding = new Thickness(3), Margin = new Thickness(1),
                Content = new Image { Source = emo.Image, Width = 22, Height = 22 }, ToolTip = emo.ToolTip
            };
            var e = emo;
            b.Click += (_, _) => { InsertText(e.Code + " "); EmoticonPopup.IsOpen = false; };
            EmoticonGrid.Children.Add(b);
        }

        MyPicture.SetBinding(DisplayPicture.SourceProperty, new Binding(nameof(Session.MyPicture)) { Source = _s });
        MyPicture.SetBinding(DisplayPicture.StatusProperty, new Binding(nameof(Session.MyStatus)) { Source = _s });
        MyPicture.SetBinding(DisplayPicture.NickProperty, new Binding(nameof(Session.MyNick)) { Source = _s });

        ConfigureForKind();
        foreach (var line in conv.Lines.ToList()) Append(line);
        History.ScrollToEnd();

        conv.LineAdded += OnLine;
        conv.TypingChanged += UpdateTyping;
        conv.PropertyChanged += Conv_PropertyChanged;
        _s.Friends.Contacts.CollectionChanged += Friends_Changed;

        _typingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _typingTimer.Tick += (_, _) =>
        {
            UpdateTyping();
            if (Input.Text.Length > 0 && (DateTime.Now - _lastKey).TotalSeconds > 6) _s.SendTyping(Conversation, false);
        };
        _typingTimer.Start();

        Activated += (_, _) => Input.Focus();
        Loaded += (_, _) => Input.Focus();
        UpdateHeader();
        UpdateLastReceived();
    }

    // setup depending on if its a channel, pm or the server window

    private void ConfigureForKind()
    {
        var c = Conversation;
        if (c.IsServer)
        {
            foreach (UIElement child in Toolbar.Children) child.Visibility = Visibility.Collapsed;
            SideColumn.Width = new GridLength(0);
            NudgeButton.Visibility = Visibility.Collapsed;
            EmoticonButton.Visibility = Visibility.Collapsed;
            return;
        }

        if (c.IsChannel)
        {
            ProfileButton.Visibility = AddFriendButton.Visibility = Visibility.Collapsed;
            TheirPicture.IsGroup = true;
            TheirPicture.Nick = c.Target;
            TheirPicture.Width = TheirPicture.Height = 72;
            MembersPane.Visibility = Visibility.Visible;
            BindMembers();
        }
        else
        {
            InviteButton.Visibility = TopicButton.Visibility = MembersButton.Visibility = LeaveButton.Visibility = Visibility.Collapsed;
            TheirPicture.Nick = c.Target;
            AttachContact();
        }
    }

    void BindMembers()
    {
        MemberList.ItemsSource = Conversation.Members?.Contacts;
        UpdateHeader();
        if (Conversation.Members != null)
            Conversation.Members.Contacts.CollectionChanged += (_, _) => UpdateHeader();
    }

    private void AttachContact()
    {
        if (_contact != null) _contact.PropertyChanged -= Contact_PropertyChanged;
        _contact = _s.Friends.Find(Conversation.Target);
        if (_contact != null) _contact.PropertyChanged += Contact_PropertyChanged;
        AddFriendButton.Visibility = _contact == null ? Visibility.Visible : Visibility.Collapsed;
        UpdateHeader();
    }

    void Friends_Changed(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (!Conversation.IsChannel && !Conversation.IsServer) AttachContact();
    }

    private void Contact_PropertyChanged(object sender, PropertyChangedEventArgs e) => UpdateHeader();

    void Conv_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Conversation.IsJoined))
        {
            if (Conversation.IsChannel && Conversation.IsJoined) BindMembers();
            UpdateHeader();
        }
        else if (e.PropertyName is nameof(Conversation.Topic) or nameof(Conversation.Target))
        {
            if (e.PropertyName == nameof(Conversation.Target)) { TheirPicture.Nick = Conversation.Target; AttachContact(); }
            UpdateHeader();
        }
    }

    private void UpdateHeader()
    {
        var c = Conversation;
        if (c.IsServer)
        {
            Title = "Server messages";
            HeaderName.Text = _s.Irc?.NetworkName ?? _s.Settings.Server;
            HeaderStatus.Text = _s.IsSignedIn ? "(Connected)" : "(Not connected)";
            HeaderSub.Text = "Everything the server says shows up here. You can type raw IRC commands, for example LIST or MOTD.";
            return;
        }
        if (c.IsChannel)
        {
            int n = c.Members?.Contacts.Count ?? 0;
            Title = $"{c.Target} ({n} {(n == 1 ? "person" : "people")})";
            HeaderName.Text = c.Target;
            HeaderStatus.Text = c.IsJoined ? $"({n} {(n == 1 ? "person" : "people")})" : "(You're not in this channel)";
            HeaderSub.Text = string.IsNullOrWhiteSpace(c.Topic) ? "No topic is set." : Formatting.Strip(c.Topic);
            HeaderSub.ToolTip = HeaderSub.Text;
            LeaveButton.Visibility = c.IsJoined ? Visibility.Visible : Visibility.Collapsed;
            RejoinButton.Visibility = c.IsJoined ? Visibility.Collapsed : Visibility.Visible;
            TheirPicture.Status = c.IsJoined ? UserStatus.Available : UserStatus.Offline;
            return;
        }
        var status = _contact?.Status ?? UserStatus.Available;
        Title = c.Target;
        HeaderName.Text = c.Target;
        HeaderStatus.Text = $"({StatusText.Of(status)})";
        HeaderSub.Text = _contact?.PersonalMessage ?? "";
        TheirPicture.Status = status;
    }

    // chat history

    void OnLine(ChatLine line)
    {
        var sv = FindScroll();
        bool atBottom = sv == null || sv.VerticalOffset >= sv.ScrollableHeight - 24 || line.IsSelf;
        Append(line);
        if (atBottom) History.ScrollToEnd();
        UpdateLastReceived();
        if (Conversation.IsServer) UpdateHeader();
    }

    private ScrollViewer FindScroll()
    {
        if (History.Template?.FindName("PART_ContentHost", History) is ScrollViewer sv) return sv;
        return null;
    }

    void Append(ChatLine line)
    {
        MessageRenderer.Append(Doc, line, ref _lastSender, _s.Settings.ShowTimestamps);
        while (Doc.Blocks.Count > 1500) Doc.Blocks.Remove(Doc.Blocks.FirstBlock);
    }

    private void UpdateLastReceived()
    {
        var t = Conversation.LastReceived;
        LastReceived.Text = t is { } dt ? $"Last message received at {dt:t} on {dt:d}." : "";
    }

    void UpdateTyping()
    {
        var nicks = Conversation.TypingNicks;
        TypingText.Text = nicks.Count switch
        {
            0 => "",
            1 => $"{nicks[0]} is typing a message...",
            2 => $"{nicks[0]} and {nicks[1]} are typing...",
            _ => "Several people are typing..."
        };
    }

    // typing box

    private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab) _tab = null;

        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            Send();
        }
        else if (e.Key == Key.Up && Input.GetLineIndexFromCharacterIndex(Input.CaretIndex) == 0 && _sent.Count > 0)
        {
            e.Handled = true;
            _historyIndex = _historyIndex < 0 ? _sent.Count - 1 : Math.Max(0, _historyIndex - 1);
            Input.Text = _sent[_historyIndex];
            Input.CaretIndex = Input.Text.Length;
        }
        else if (e.Key == Key.Down && _historyIndex >= 0)
        {
            e.Handled = true;
            _historyIndex++;
            if (_historyIndex >= _sent.Count) { _historyIndex = -1; Input.Text = ""; }
            else { Input.Text = _sent[_historyIndex]; Input.CaretIndex = Input.Text.Length; }
        }
        else if (e.Key == Key.Tab && Conversation.IsChannel)
        {
            e.Handled = true;
            CompleteNick();
        }
    }

    // tab completion for nicks. press tab again to cycle through matches
    // TODO: should probably prefer people who talked recently like hexchat does
    void CompleteNick()
    {
        if (Conversation.Members == null) return;
        if (_tab == null)
        {
            int caret = Input.CaretIndex;
            int start = caret;
            while (start > 0 && !char.IsWhiteSpace(Input.Text[start - 1])) start--;
            var prefix = Input.Text[start..caret];
            if (prefix.Length == 0) return;
            var matches = Conversation.Members.Contacts.Select(c => c.Nick)
                .Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (matches.Count == 0) return;
            _tab = (prefix, matches, -1, start);
        }
        var t = _tab.Value;
        t.index = (t.index + 1) % t.matches.Count;
        int end = Input.CaretIndex;
        var completion = t.matches[t.index] + (t.start == 0 ? ": " : " ");
        Input.Text = Input.Text[..t.start] + completion + Input.Text[end..];
        Input.CaretIndex = t.start + completion.Length;
        _tab = t;
    }

    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        _lastKey = DateTime.Now;
        bool typing = Input.Text.Length > 0 && !Input.Text.StartsWith('/');
        _s.SendTyping(Conversation, typing);
    }

    void Send_Click(object sender, RoutedEventArgs e) => Send();

    private void Send()
    {
        var text = Input.Text.TrimEnd();
        if (text.Length == 0) return;
        _sent.Add(text);
        if (_sent.Count > 50) _sent.RemoveAt(0);
        _historyIndex = -1;
        Input.Clear();

        if (text.Equals("/clear", StringComparison.OrdinalIgnoreCase)) { Doc.Blocks.Clear(); _lastSender = null; return; }
        _s.SendInput(Conversation, text);
        Input.Focus();
    }

    void InsertText(string s)
    {
        int caret = Input.CaretIndex;
        Input.Text = Input.Text.Insert(caret, s);
        Input.CaretIndex = caret + s.Length;
        Input.Focus();
    }

    // toolbar buttons

    private void Emoticon_Click(object sender, RoutedEventArgs e) => EmoticonPopup.IsOpen = !EmoticonPopup.IsOpen;

    void Nudge_Click(object sender, RoutedEventArgs e)
    {
        _s.SendNudge(Conversation);
        Shake();
    }

    private void Invite_Click(object sender, RoutedEventArgs e)
    {
        var nick = InputDialog.Ask(this, "Invite someone", $"Who would you like to invite to {Conversation.Target}?", "");
        if (!string.IsNullOrWhiteSpace(nick)) _s.SendInput(Conversation, "/invite " + nick.Trim());
    }

    void Profile_Click(object sender, RoutedEventArgs e) => _s.Irc?.Send("WHOIS " + Conversation.Target);
    private void AddFriend_Click(object sender, RoutedEventArgs e) { _s.AddFriend(Conversation.Target); AttachContact(); }

    void Topic_Click(object sender, RoutedEventArgs e)
    {
        var topic = InputDialog.Ask(this, "Change topic", $"Type a new topic for {Conversation.Target}:", Formatting.Strip(Conversation.Topic ?? ""));
        if (topic != null) _s.SendInput(Conversation, "/topic " + topic);
    }

    private void Members_Click(object sender, RoutedEventArgs e)
    {
        bool show = MembersButton.IsChecked == true;
        MembersPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        TheirPicture.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MyPicture.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SideColumn.Width = show ? new GridLength(132) : new GridLength(0);
    }

    void Leave_Click(object sender, RoutedEventArgs e) => _s.LeaveChannel(Conversation);
    private void Rejoin_Click(object sender, RoutedEventArgs e) => _s.JoinChannel(Conversation.Target);

    void Member_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (MemberList.SelectedItem is Contact c) _s.OpenPrivate(c.Nick, true);
    }

    // NUDGE. wobbles the window around for ~0.7s

    public void Shake()
    {
        if (WindowState != WindowState.Normal) { Activate(); return; }
        double left = Left, top = Top;
        var rnd = new Random();
        int ticks = 0;
        var t = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        t.Tick += (_, _) =>
        {
            ticks++;
            if (ticks > 45) { t.Stop(); Left = left; Top = top; return; }
            double amp = 9 * (1 - ticks / 50.0);
            Left = left + (rnd.NextDouble() * 2 - 1) * amp;
            Top = top + (rnd.NextDouble() * 2 - 1) * amp;
        };
        t.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _typingTimer.Stop();
        _s.SendTyping(Conversation, false);
        Conversation.LineAdded -= OnLine;
        Conversation.TypingChanged -= UpdateTyping;
        Conversation.PropertyChanged -= Conv_PropertyChanged;
        _s.Friends.Contacts.CollectionChanged -= Friends_Changed;
        if (_contact != null) _contact.PropertyChanged -= Contact_PropertyChanged;
        _s.CloseConversation(Conversation);
        base.OnClosed(e);
    }
}
