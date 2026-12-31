using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Nox.Avalonia;

namespace CryBits.Editor.Panels.Shell;

/// <summary>The open game: header, toolbar, the module and the status bar.</summary>
public sealed partial class WorkspaceView : UserControl
{
    // The tabs, and the panel under them when it is open.
    private const double OpenDock = 192;
    private const double ClosedDock = 32;

    // One dock for every module, so its state and scroll position follow the author.
    private readonly ProblemsDock _dock = new();
    private ModuleLayout? _layout;

    /// <summary>Creates the view.</summary>
    public WorkspaceView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<ContentControl>("ModuleHost")!.LayoutUpdated += (_, _) => PlaceDock();
    }

    // Each module owns its side panels, which run full height, so the dock goes under its center.
    private void PlaceDock()
    {
        var layout = this.FindControl<ContentControl>("ModuleHost")!
            .GetVisualDescendants()
            .OfType<ModuleLayout>()
            .FirstOrDefault();
        if (layout is null || DataContext is not ShellViewModel shell)
        {
            return;
        }

        if (!ReferenceEquals(layout, _layout))
        {
            _layout?.Bottom = null;
            _layout = layout;
            _dock.DataContext = shell;
            layout.Bottom = _dock;
        }

        var height = shell.IsBottomPanelOpen ? OpenDock : ClosedDock;
        if (layout.BottomHeight != height)
        {
            layout.BottomHeight = height;
        }
    }
}
