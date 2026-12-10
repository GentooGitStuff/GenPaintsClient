using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GenPaintsClient.Core;
using GenPaintsClient.Views;
using WinForms = System.Windows.Forms;

namespace GenPaintsClient;

// app startup + tray icon + the chat window juggling all live in here now.
// yes this file does too much. it works so im leaving it
public partial class App : Application
{
    public static WinForms.NotifyIcon Tray;
    public static bool ReallyQuitting = false;
    static bool toldThemAboutTray = false;

    static Dictionary<Conversation, ChatWindow> openChats = new();
    static int cascade = 0;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (s, ex) =>
        {
            // dont crash the whole thing over one bad line, just dump it in the server window
            ex.Handled = true;
            Session.Current.Server.Add(new ChatLine { Kind = LineKind.Error, Text = "Internal error: " + ex.Exception.Message });
        };

        var main = new MainWindow();
        MainWindow = main;
        SetupTray();
        HookSession(Session.Current);
        main.Show();
    }

    // ===== tray icon =====

    static void SetupTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/GenPaintsClient.ico")).Stream;
        Tray = new WinForms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream),
            Text = "GenPaint's Client",
            Visible = true
        };
        Tray.DoubleClick += (s, e) => ShowMain();
        Tray.BalloonTipClicked += (s, e) => ShowMain();
        Tray.MouseUp += (s, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Right) BuildTrayMenu().IsOpen = true;
        };
    }

    // using a wpf menu here instead of the winforms one so it gets the win7 look like everything else
    static System.Windows.Controls.ContextMenu BuildTrayMenu()
    {
        var s = Session.Current;
        var menu = new System.Windows.Controls.ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };

        var open = new System.Windows.Controls.MenuItem { Header = "Open GenPaint's Client", FontWeight = FontWeights.Bold };
        open.Click += (a, b) => ShowMain();
        menu.Items.Add(open);
        menu.Items.Add(new System.Windows.Controls.Separator());

        if (s.IsSignedIn)
        {
            foreach (var st in new[] { UserStatus.Available, UserStatus.Busy, UserStatus.Away, UserStatus.BeRightBack })
            {
                var mi = new System.Windows.Controls.MenuItem
                {
                    Header = StatusText.Of(st),
                    Icon = new Controls.StatusOrb { Status = st, Width = 12, Height = 12 },
                    IsChecked = s.MyStatus == st
                };
                var copy = st;
                mi.Click += (a, b) => s.MyStatus = copy;
                menu.Items.Add(mi);
            }
            menu.Items.Add(new System.Windows.Controls.Separator());
            var signOut = new System.Windows.Controls.MenuItem { Header = "Sign out" };
            signOut.Click += (a, b) => _ = s.SignOutAsync();
            menu.Items.Add(signOut);
        }

        var exit = new System.Windows.Controls.MenuItem { Header = "Exit" };
        exit.Click += (a, b) => QuitForReal();
        menu.Items.Add(exit);

        // menu wont close when you click away unless something of ours has focus. classic win32 nonsense
        menu.Opened += (a, b) =>
        {
            var src = (HwndSource)PresentationSource.FromVisual(menu);
            if (src != null) SetForegroundWindow(src.Handle);
        };
        return menu;
    }

    public static void ShowMain()
    {
        var w = Current.MainWindow;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    // called when someone hits the X on the contact list
    public static void HideToTray()
    {
        Current.MainWindow.Hide();
        if (!toldThemAboutTray)
        {
            toldThemAboutTray = true;
            Tray.ShowBalloonTip(3000, "GenPaint's Client is still running",
                "It's down here in the tray. Right-click the icon and pick Exit to close it completely.", WinForms.ToolTipIcon.Info);
        }
    }

    public static async void QuitForReal()
    {
        ReallyQuitting = true;
        if (Session.Current.IsSignedIn) await Session.Current.SignOutAsync();
        Tray.Visible = false;
        Tray.Dispose();
        foreach (Window w in Current.Windows.Cast<Window>().ToList()) w.Close();
        Current.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Session.Current.Settings.Save();
        if (Tray != null) Tray.Visible = false; // otherwise the ghost icon hangs around til you mouse over it
        base.OnExit(e);
    }

    // ===== chat windows =====

    static void HookSession(Session s)
    {
        s.ConversationRequested += (conv, activate) => OpenChat(conv, activate);
        s.ConversationClosed += conv => openChats.Remove(conv);
        s.ToastRequested += (title, body, nick, click) => ToastWindow.Show(title, body, nick, click);

        s.Attention += (conv, line) =>
        {
            openChats.TryGetValue(conv, out var w);
            if (w != null && w.IsActive) return; // theyre looking at it already
            Sounds.Message();
            if (w == null) return;
            Flash(w);
            if (!conv.IsChannel && w.WindowState == WindowState.Minimized)
                ToastWindow.Show(line.Sender + " says:", Formatting.Strip(line.Text ?? ""), line.Sender, () => OpenChat(conv, true));
        };

        s.NudgeArrived += (conv, from) =>
        {
            var w = OpenChat(conv, false);
            Sounds.Nudge();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Shake();
            if (!w.IsActive) Flash(w);
        };
    }

    public static ChatWindow OpenChat(Conversation conv, bool activate)
    {
        if (openChats.TryGetValue(conv, out var existing))
        {
            if (activate)
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
            }
            return existing;
        }

        var w = new ChatWindow(conv) { ShowActivated = activate };

        // put it to the left of the contact list, stepping down a bit each time so they dont stack exactly
        var area = SystemParameters.WorkArea;
        var main = Current.MainWindow;
        double left = area.Left + 60;
        if (main != null && main.IsVisible && main.Left > area.Left + w.Width + 40) left = main.Left - w.Width - 20;
        w.Left = Math.Max(area.Left, left - (cascade % 6) * 26);
        w.Top = area.Top + 60 + (cascade % 6) * 26;
        cascade++;

        openChats[conv] = w;
        w.Show();
        if (!activate) Flash(w);
        return w;
    }

    // ===== taskbar flashing (win32) =====

    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO pwfi);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);

    // flashes the taskbar button orange until you click on the window
    public static void Flash(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        if (h == IntPtr.Zero) return;
        var fi = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = h,
            dwFlags = 3 | 12, // FLASHW_ALL | FLASHW_TIMERNOFG
            uCount = uint.MaxValue,
            dwTimeout = 0
        };
        FlashWindowEx(ref fi);
    }
}
