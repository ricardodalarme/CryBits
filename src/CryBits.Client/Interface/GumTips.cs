using Gum;
using Gum.Wireframe;
using RenderingLibrary.Graphics;

namespace CryBits.Client.Interface;

/// <summary>The tooltip and list-row hints shown under the pointer.</summary>
internal sealed class GumTips(GumInterface view)
{
    private readonly Dictionary<GraphicalUiElement, string> _hints = [];
    internal Tooltip? Tooltip { get; private set; }

    public void Reset()
    {
        Tooltip?.Visual.RemoveFromRoot();
        _hints.Clear();
        Tooltip = new Tooltip();
        Tooltip.Visual.AddToRoot();
    }

    public void SetHint(GraphicalUiElement element, string? hint)
    {
        if (hint is null)
        {
            _hints.Remove(element);
        }
        else
        {
            _hints[element] = hint;
        }
    }

    public string? Text() => Tooltip is { Visual.Visible: true } shown ? GumScreenLoader.TextIn(shown.Visual) : null;

    public void Show()
    {
        if (Tooltip is null)
        {
            return;
        }

        var cursor = GumService.Default.Cursor;
        var over = cursor.VisualOver;
        ItemGridTooltip? found = null;
        foreach (var grid in view.Binder.Grids)
        {
            found = grid.TooltipAt(over);
            if (found is not null)
            {
                break;
            }
        }

        if (found is { } tip)
        {
            var color =
                tip.Accent is { } tint ? new Microsoft.Xna.Framework.Color(tint.R, tint.G, tint.B, tint.A)
                : tip.Rarity == ItemRarity.Common ? new Microsoft.Xna.Framework.Color(255, 255, 255, 255)
                : ItemGrid.RarityColor(tip.Rarity);
            Tooltip.Show(
                tip.Text,
                color,
                (int)cursor.XRespectingGumZoomAndBounds(),
                (int)cursor.YRespectingGumZoomAndBounds()
            );
        }
        else if (HintAt(over) is { } hint)
        {
            Tooltip.Show(
                hint,
                null,
                (int)cursor.XRespectingGumZoomAndBounds(),
                (int)cursor.YRespectingGumZoomAndBounds()
            );
        }
        else
        {
            Tooltip.Show(
                null,
                null,
                (int)cursor.XRespectingGumZoomAndBounds(),
                (int)cursor.YRespectingGumZoomAndBounds()
            );
        }
    }

    // The hint of the list row under the pointer; a row's text is a child of its button.
    private string? HintAt(IRenderableIpso? over)
    {
        for (var at = over as GraphicalUiElement; at is not null; at = at.Parent)
        {
            if (_hints.TryGetValue(at, out var hint))
            {
                return hint;
            }
        }

        return null;
    }
}
