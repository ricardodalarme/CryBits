using CryBits.Content.Catalogs;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The read-only panels of a kind, top to bottom: preview, results, used by.</summary>
internal sealed class SideStackViewModel(IReadOnlyList<SidePanelViewModel> panels) : ViewModelBase, IDisposable
{
    public IReadOnlyList<SidePanelViewModel> Panels => panels;

    public void Refresh(object? definition, ContentSnapshot draft)
    {
        foreach (var panel in panels)
        {
            panel.Refresh(definition, draft);
        }
    }

    public void Dispose()
    {
        foreach (var panel in panels)
        {
            panel.Dispose();
        }
    }
}
