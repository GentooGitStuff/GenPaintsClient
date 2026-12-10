using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GenPaintsClient.Controls;

namespace GenPaintsClient.Views;

// tiny "type something" popup. used for join channel, change nick, topic etc
public sealed class InputDialog : AeroWindow
{
    private readonly TextBox _box;

    private InputDialog(string title, string prompt, string value)
    {
        Title = title;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        root.Children.Add(new TextBlock
        {
            Text = title, FontSize = 15, Foreground = (Brush)FindResource("HeaderText"),
            FontFamily = new FontFamily("Segoe UI Light, Segoe UI"), Margin = new Thickness(0, 0, 0, 6)
        });
        root.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        _box = new TextBox { Text = value ?? "", Height = 24, Padding = new Thickness(2, 2, 2, 2) };
        root.Children.Add(_box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "OK", Width = 76, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        ok.Click += (_, _) => { DialogResult = true; };
        var cancel = new Button { Content = "Cancel", Width = 76, Height = 24, IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        Content = new Border { Background = (Brush)FindResource("PaneBackground"), Child = root };
        Loaded += (_, _) => { _box.Focus(); _box.CaretIndex = _box.Text.Length; };
    }

    // null if they hit cancel
    public static string Ask(Window owner, string title, string prompt, string value)
    {
        var d = new InputDialog(title, prompt, value) { Owner = owner };
        return d.ShowDialog() == true ? d._box.Text : null;
    }
}
