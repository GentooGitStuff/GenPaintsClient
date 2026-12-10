using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace GenPaintsClient.Controls;

// base window for everything. the actual glass frame look is the style in Themes/Aero.xaml,
// this just hooks up the min/max/close buttons
public class AeroWindow : Window
{
    public AeroWindow()
    {
        SetResourceReference(StyleProperty, typeof(AeroWindow));
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => SystemCommands.MaximizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand, (_, _) => SystemCommands.RestoreWindow(this)));
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/GenPaintsClient.ico"));
    }
}
