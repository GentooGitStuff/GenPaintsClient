using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GenPaintsClient.Controls;
using GenPaintsClient.Core;

namespace GenPaintsClient.Views;

// the popup that slides up from the bottom right like "bob has just signed in."
// stacks up to 4 then starts kicking the oldest one out
public sealed class ToastWindow : Window
{
    private static readonly List<ToastWindow> Open = new();
    const double W = 214, H = 118, Gap = 6;
    private readonly DispatcherTimer _life;
    double _targetTop;

    private ToastWindow(string title, string body, string nick, Action onClick)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Width = W; Height = H;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        Cursor = Cursors.Hand;

        var frame = new Border
        {
            CornerRadius = new CornerRadius(5),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x5B, 0x7C, 0xA8)),
            BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.FindResource("GlassBrush"),
            Margin = new Thickness(0, 0, 4, 4),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 2, BlurRadius = 6, Opacity = 0.4 }
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        grid.RowDefinitions.Add(new RowDefinition());

        var head = new DockPanel { Margin = new Thickness(6, 0, 4, 0) };
        head.Children.Add(new Image { Source = (ImageSource)Application.Current.FindResource("LogoImage"), Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0) });
        var close = new Button { Content = "✕", Style = (Style)Application.Current.FindResource("ToolButton"), Padding = new Thickness(4, 0, 4, 0), FontSize = 10 };
        close.Click += (_, e) => { e.Handled = true; FadeOut(); };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = "GenPaint's Client", Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x39, 0x5B)), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 });
        grid.Children.Add(head);

        var pane = new Border
        {
            Margin = new Thickness(4, 0, 4, 4), CornerRadius = new CornerRadius(3),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x9D, 0xB4, 0xD3)), BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.FindResource("SceneBrush"), Padding = new Thickness(8)
        };
        Grid.SetRow(pane, 1);
        var body2 = new DockPanel();
        var friend = Session.Current.Friends.Find(nick);
        var pic = new DisplayPicture { Width = 54, Height = 54, Nick = nick, Status = friend?.Status ?? UserStatus.Available, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(pic, Dock.Left);
        body2.Children.Add(pic);
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        text.Inlines.Add(new System.Windows.Documents.Run(title) { FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0x30, 0x60)) });
        text.Inlines.Add(new System.Windows.Documents.LineBreak());
        text.Inlines.Add(new System.Windows.Documents.Run(body.Length > 90 ? body[..90] + "..." : body) { Foreground = Brushes.Black });
        body2.Children.Add(text);
        pane.Child = body2;
        grid.Children.Add(pane);
        frame.Child = grid;
        Content = frame;

        MouseLeftButtonUp += (_, _) => { onClick?.Invoke(); FadeOut(); };
        _life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _life.Tick += (_, _) => { if (!IsMouseOver) FadeOut(); };
    }

    public static void Show(string title, string body, string nick, Action onClick)
    {
        if (Open.Count >= 4) Open[0].Close();
        var t = new ToastWindow(title, body ?? "", nick, onClick);
        var area = SystemParameters.WorkArea;
        t.Left = area.Right - W - 8;
        t._targetTop = area.Bottom - (H + Gap) * (Open.Count + 1);
        t.Top = area.Bottom;
        t.Opacity = 0;
        Open.Add(t);
        t.Closed += (_, _) => { Open.Remove(t); Restack(); };
        t.Show();

        var dur = new Duration(TimeSpan.FromMilliseconds(320));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        t.BeginAnimation(TopProperty, new DoubleAnimation(area.Bottom, t._targetTop, dur) { EasingFunction = ease });
        t.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
        t._life.Start();
    }

    static void Restack()
    {
        var area = SystemParameters.WorkArea;
        for (int i = 0; i < Open.Count; i++)
        {
            var w = Open[i];
            w._targetTop = area.Bottom - (H + Gap) * (i + 1);
            w.BeginAnimation(TopProperty, new DoubleAnimation(w.Top, w._targetTop, TimeSpan.FromMilliseconds(200)));
        }
    }

    private bool _closing;
    void FadeOut()
    {
        if (_closing) return;
        _closing = true;
        _life.Stop();
        var a = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(400));
        a.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, a);
    }
}
