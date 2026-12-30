using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Shell;

/// <summary>Project, history and play commands.</summary>
public sealed partial class ShellToolbar : UserControl
{
    /// <summary>Creates the view.</summary>
    public ShellToolbar()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
