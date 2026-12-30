using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Shell;

/// <summary>The brand, the module tabs and the assistant switch.</summary>
public sealed partial class ShellHeader : UserControl
{
    /// <summary>Creates the view.</summary>
    public ShellHeader()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
