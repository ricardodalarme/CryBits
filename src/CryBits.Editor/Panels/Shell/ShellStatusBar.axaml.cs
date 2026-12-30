using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Shell;

/// <summary>The status message, the project and the counts.</summary>
public sealed partial class ShellStatusBar : UserControl
{
    /// <summary>Creates the view.</summary>
    public ShellStatusBar()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
