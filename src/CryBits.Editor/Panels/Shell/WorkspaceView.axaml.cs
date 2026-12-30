using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Shell;

/// <summary>The panels of one open project.</summary>
public sealed partial class WorkspaceView : UserControl
{
    /// <summary>Creates the view.</summary>
    public WorkspaceView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
