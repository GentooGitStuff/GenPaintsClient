using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GenPaintsClient.Controls;
using GenPaintsClient.Core;
using Microsoft.Win32;

namespace GenPaintsClient.Views;

public partial class MainWindow : AeroWindow
{
    private readonly Session _s = Session.Current;
    static readonly UserStatus[] SignInStatuses = { UserStatus.Available, UserStatus.Busy, UserStatus.Away, UserStatus.BeRightBack };

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _s;

        var st = _s.Settings;
        if (!double.IsNaN(st.ListLeft) && st.ListLeft > SystemParameters.VirtualScreenLeft - 50 && st.ListLeft < SystemParameters.VirtualScreenWidth - 100)
        { Left = st.ListLeft; Top = Math.Max(0, st.ListTop); }
        else { Left = SystemParameters.WorkArea.Right - Width - 40; Top = SystemParameters.WorkArea.Top + 40; }
        Width = Math.Max(MinWidth, st.ListWidth);
        Height = Math.Max(MinHeight, st.ListHeight);

        foreach (var s in SignInStatuses) StatusCombo.Items.Add(StatusItem(s));
        StatusCombo.SelectedIndex = Math.Max(0, Array.IndexOf(SignInStatuses, _s.MyStatus));

        NickBox.Text = st.RememberMe ? st.Nick : "";
        RememberMe.IsChecked = st.RememberMe;
        RememberPassword.IsChecked = st.RememberPassword;
        AutoSignIn.IsChecked = st.SignInAutomatically;
        if (st.RememberPassword) PasswordBox.Password = st.GetPassword();
        ServerBox.Text = st.Server;
        PortBox.Text = st.Port.ToString();
        SslBox.IsChecked = st.UseSsl;
        InvalidCertBox.IsChecked = st.AcceptInvalidCertificates;
        AutoJoinBox.Text = st.AutoJoin;
        UpdatePictures();
        StatusCombo.SelectionChanged += (_, _) => UpdatePictures();
        NickBox.TextChanged += (_, _) => UpdatePictures();

        _s.PropertyChanged += Session_PropertyChanged;
        _s.SignedIn += OnSignedIn;
        _s.SignedOut += OnSignedOut;

        Loaded += (_, _) =>
        {
            if (string.IsNullOrEmpty(NickBox.Text)) NickBox.Focus(); else PasswordBox.Focus();
            if (st.SignInAutomatically && !string.IsNullOrWhiteSpace(st.Nick)) SignIn_Click(null, null);
        };
    }

    private static FrameworkElement StatusItem(UserStatus s)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Tag = s };
        sp.Children.Add(new StatusOrb { Status = s, Width = 12, Height = 12, Margin = new Thickness(0, 0, 6, 0) });
        sp.Children.Add(new TextBlock { Text = StatusText.Of(s) });
        return sp;
    }

    void Session_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Session.MyPicture) or nameof(Session.MyStatus) or nameof(Session.MyNick)) UpdatePictures();
        if (e.PropertyName == nameof(Session.MyNick)) Title = string.IsNullOrEmpty(_s.MyNick) ? "GenPaint's Client" : $"GenPaint's Client";
    }

    private void UpdatePictures()
    {
        foreach (var p in new[] { SignInPicture, SigningPicture })
        {
            p.Source = _s.MyPicture;
            p.Status = (StatusCombo.SelectedItem as FrameworkElement)?.Tag is UserStatus us ? us : UserStatus.Available;
            p.Nick = string.IsNullOrEmpty(NickBox.Text) ? "GenPaint" : NickBox.Text;
        }
        SigningPicture.Status = UserStatus.Offline;
    }

    // ---- signing in ----

    async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        var nick = NickBox.Text.Trim();
        if (nick.Length == 0 || nick.Any(char.IsWhiteSpace) || char.IsDigit(nick[0]) || nick[0] == '-' || nick.Length > 30)
        {
            ShowError("Please type a nickname with no spaces that doesn't start with a number.");
            NickBox.Focus();
            return;
        }
        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
        {
            ShowError("The server port must be a number between 1 and 65535.");
            ServerPanel.Visibility = Visibility.Visible;
            return;
        }

        var st = _s.Settings;
        st.Nick = RememberMe.IsChecked == true ? nick : "";
        st.RememberMe = RememberMe.IsChecked == true;
        st.RememberPassword = RememberPassword.IsChecked == true;
        st.SignInAutomatically = AutoSignIn.IsChecked == true;
        st.SetPassword(st.RememberPassword ? PasswordBox.Password : null);
        st.Server = string.IsNullOrWhiteSpace(ServerBox.Text) ? "irc.libera.chat" : ServerBox.Text.Trim();
        st.Port = port;
        st.UseSsl = SslBox.IsChecked == true;
        st.AcceptInvalidCertificates = InvalidCertBox.IsChecked == true;
        st.AutoJoin = AutoJoinBox.Text;
        st.Save();

        _s.MyStatus = (StatusCombo.SelectedItem as FrameworkElement)?.Tag is UserStatus us ? us : UserStatus.Available;

        ErrorText.Visibility = Visibility.Collapsed;
        SignInForm.Visibility = Visibility.Collapsed;
        SigningPanel.Visibility = Visibility.Visible;
        UpdatePictures();
        ((Storyboard)Resources["Spin"]).Begin(this, true);

        await _s.SignInAsync(nick, PasswordBox.Password);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _ = _s.SignOutAsync();

    void OnSignedIn()
    {
        ((Storyboard)Resources["Spin"]).Stop(this);
        SignInPanel.Visibility = Visibility.Collapsed;
        ContactsPanel.Visibility = Visibility.Visible;
        PersonalMessageBox.Text = _s.PersonalMessage;
    }

    private void OnSignedOut(string reason)
    {
        ((Storyboard)Resources["Spin"]).Stop(this);
        ContactsPanel.Visibility = Visibility.Collapsed;
        SignInPanel.Visibility = Visibility.Visible;
        SigningPanel.Visibility = Visibility.Collapsed;
        SignInForm.Visibility = Visibility.Visible;
        if (!string.IsNullOrEmpty(reason)) ShowError(reason);
        else ErrorText.Visibility = Visibility.Collapsed;
        if (!string.IsNullOrEmpty(reason) && WindowState == WindowState.Minimized) App.Flash(this);
    }

    void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void PasswordBox_Changed(object sender, RoutedEventArgs e)
        => PasswordHint.Visibility = PasswordBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    void ServerToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = ServerPanel.Visibility != Visibility.Visible;
        ServerPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ServerToggle.Content = show ? "Server settings ▴" : "Server settings ▾";
    }

    private void Ssl_Changed(object sender, RoutedEventArgs e)
    {
        if (PortBox == null) return;
        if (SslBox.IsChecked == true && PortBox.Text == "6667") PortBox.Text = "6697";
        else if (SslBox.IsChecked != true && PortBox.Text == "6697") PortBox.Text = "6667";
    }

    // ---- my picture / status / name ----

    void Picture_Click(object sender, MouseButtonEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose a display picture",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp|All files|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            _s.SetPicture(dlg.FileName);
            UpdatePictures();
        }
    }

    private void NameButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = NameButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var s in SignInStatuses)
        {
            var mi = new MenuItem
            {
                Header = StatusText.Of(s),
                Icon = new StatusOrb { Status = s, Width = 12, Height = 12 },
                IsChecked = _s.MyStatus == s
            };
            var status = s;
            mi.Click += (_, _) => _s.MyStatus = status;
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Change display picture...", () => Picture_Click(null, null)));
        menu.Items.Add(Item("Change nickname...", ChangeNick));
        menu.Items.Add(new Separator());
        menu.Items.Add(Toggle("Play sounds", _s.Settings.PlaySounds, v => { _s.Settings.PlaySounds = v; Sounds.Enabled = v; }));
        menu.Items.Add(Toggle("Show sign-in alerts for friends", _s.Settings.ShowJoinToasts, v => _s.Settings.ShowJoinToasts = v));
        menu.Items.Add(Toggle("Show message times", _s.Settings.ShowTimestamps, v => _s.Settings.ShowTimestamps = v));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Server messages", _s.OpenServer));
        menu.Items.Add(Item("Sign out", () => _ = _s.SignOutAsync()));
        menu.Items.Add(Item("Exit", App.QuitForReal));
        menu.IsOpen = true;
    }

    MenuItem Item(string header, Action action)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => action();
        return mi;
    }

    private MenuItem Toggle(string header, bool value, Action<bool> set)
    {
        var mi = new MenuItem { Header = header, IsCheckable = true, IsChecked = value };
        mi.Click += (_, _) => { set(mi.IsChecked); _s.Settings.Save(); };
        return mi;
    }

    void ChangeNick()
    {
        var nick = InputDialog.Ask(this, "Change nickname", "Type the nickname you'd like other people to see:", _s.MyNick);
        if (!string.IsNullOrWhiteSpace(nick) && _s.Irc?.IsRegistered == true) _s.Irc.Send("NICK " + nick.Trim().Replace(' ', '_'));
    }

    private void PersonalMessage_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { _s.PersonalMessage = PersonalMessageBox.Text; Keyboard.ClearFocus(); ContactTree.Focus(); }
        else if (e.Key == Key.Escape) { PersonalMessageBox.Text = _s.PersonalMessage; ContactTree.Focus(); }
    }

    void PersonalMessage_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => _s.PersonalMessage = PersonalMessageBox.Text;

    // ---- contact list ----

    private void Search_Changed(object sender, TextChangedEventArgs e) => _s.ApplyFilter(SearchBox.Text);

    static TreeViewItem ItemFrom(DependencyObject d)
    {
        while (d != null && d is not TreeViewItem) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as TreeViewItem;
    }

    private void Tree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        var item = ItemFrom(e.OriginalSource as DependencyObject);
        if (item == null) return;
        if (item.DataContext is Contact c) { _s.OpenPrivate(c.Nick, true); e.Handled = true; }
        else if (item.DataContext is ContactGroup g && g.IsChannel && e.OriginalSource is not System.Windows.Controls.Primitives.ToggleButton)
        {
            _s.OpenChannel(g.Name);
            g.IsExpanded = !g.IsExpanded; // undo the double-click toggle
            e.Handled = true;
        }
    }

    void Tree_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (ContactTree.SelectedItem is Contact c) _s.OpenPrivate(c.Nick, true);
        else if (ContactTree.SelectedItem is ContactGroup g && g.IsChannel) _s.OpenChannel(g.Name);
    }

    private void Tree_RightClick(object sender, MouseButtonEventArgs e)
    {
        var item = ItemFrom(e.OriginalSource as DependencyObject);
        if (item == null) return;
        item.IsSelected = true;
        item.Focus();
        var menu = new ContextMenu();

        if (item.DataContext is Contact c)
        {
            menu.Items.Add(new MenuItem { Header = new TextBlock { Text = "Send an instant message", FontWeight = FontWeights.Bold } });
            ((MenuItem)menu.Items[0]).Click += (_, _) => _s.OpenPrivate(c.Nick, true);
            menu.Items.Add(Item("Send a nudge", () =>
            {
                var conv = _s.GetConversation(c.Nick);
                _s.OpenPrivate(c.Nick, true);
                _s.SendNudge(conv);
            }));
            menu.Items.Add(Item("View profile (WHOIS)", () => { _s.GetConversation(c.Nick); _s.OpenPrivate(c.Nick, true); _s.Irc?.Send("WHOIS " + c.Nick); }));
            menu.Items.Add(new Separator());
            if (c.Group.Kind == GroupKind.Conversations)
                menu.Items.Add(Item("Remove from Friends", () => _s.RemoveFriend(c)));
            else if (_s.Friends.Find(c.Nick) == null)
                menu.Items.Add(Item("Add to Friends", () => _s.AddFriend(c.Nick)));
            menu.Items.Add(Item("Copy nickname", () => Clipboard.SetText(c.Nick)));
        }
        else if (item.DataContext is ContactGroup g)
        {
            if (g.IsChannel)
            {
                var open = new MenuItem { Header = new TextBlock { Text = "Open conversation", FontWeight = FontWeights.Bold } };
                open.Click += (_, _) => _s.OpenChannel(g.Name);
                menu.Items.Add(open);
                menu.Items.Add(Item("Leave channel", () => { var conv = _s.GetConversation(g.Name, false); if (conv != null) _s.LeaveChannel(conv); }));
                menu.Items.Add(new Separator());
            }
            menu.Items.Add(Item(g.IsExpanded ? "Collapse group" : "Expand group", () => g.IsExpanded = !g.IsExpanded));
        }
        else return;

        menu.PlacementTarget = item;
        menu.IsOpen = true;
        e.Handled = true;
    }

    void Join_Click(object sender, RoutedEventArgs e)
    {
        var chan = InputDialog.Ask(this, "Join a channel", "Type the name of the channel you want to join:", "#");
        if (!string.IsNullOrWhiteSpace(chan) && chan.Trim() != "#") _s.JoinChannel(chan);
    }

    private void Server_Click(object sender, RoutedEventArgs e) => _s.OpenServer();
    void SignOut_Click(object sender, RoutedEventArgs e) => _ = _s.SignOutAsync();

    protected override void OnClosing(CancelEventArgs e)
    {
        var st = _s.Settings;
        if (WindowState == WindowState.Normal)
        {
            st.ListLeft = Left; st.ListTop = Top; st.ListWidth = Width; st.ListHeight = Height;
        }
        st.Save();

        // X just hides us in the tray. only the Exit menu item actually quits
        if (!App.ReallyQuitting)
        {
            e.Cancel = true;
            App.HideToTray();
            return;
        }
        base.OnClosing(e);
    }
}
