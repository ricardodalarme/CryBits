using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Wireframe;

namespace CryBits.Client.Interface;

public sealed partial class GumInterface
{
    /// <summary>What is visible on the current screen.</summary>
    /// <param name="scale">Window pixels per interface unit.</param>
    /// <returns>The top widgets, in drawing order.</returns>
    public IReadOnlyList<UiNode> Inspect(int scale)
    {
        if (_root is null)
        {
            return [];
        }

        var top = _root.Children is { Count: > 0 } children
            ? children.OfType<GraphicalUiElement>()
            : _root.ContainedElements.Where(static element => element.Parent is null);
        var nodes = new List<UiNode>();
        foreach (var element in top)
        {
            Inspect(element, element.Name ?? string.Empty, scale, nodes);
        }

        if (_tooltip is { Visual.Visible: true } tip && TextIn(tip.Visual) is { Length: > 0 } shown)
        {
            nodes.Add(Node(tip.Visual, "Tooltip", "Tooltip", shown, scale) with { Kind = UiNode.Group });
        }

        return nodes;
    }

    private void Inspect(GraphicalUiElement element, string name, int scale, List<UiNode> into)
    {
        if (!element.Visible || ReferenceEquals(element, _tooltip?.Visual))
        {
            return;
        }

        var control = (element as InteractiveGue)?.FormsControlAsObject;
        if (control is Button or Gum.Forms.Controls.TextBox or Gum.Forms.Controls.PasswordBox or Label or ProgressBar)
        {
            var text = control switch
            {
                PasswordBox secret => new string('*', secret.Password?.Length ?? 0),
                ProgressBar bar => $"{bar.Value:0}%",
                _ => _grids.Select(grid => grid.Describe(element)).FirstOrDefault(static d => d is not null)
                    ?? TextIn(element),
            };
            var widget = (FrameworkElement)control;
            into.Add(
                Node(element, name, control.GetType().Name, text, scale) with
                {
                    Enabled = widget.IsEnabled,
                    Focused = widget.IsFocused,
                }
            );
            return;
        }

        if (element is TextRuntime runtime)
        {
            into.Add(Node(element, name, "Text", runtime.Text ?? string.Empty, scale));
            return;
        }

        var inside = new List<UiNode>();
        var index = 0;
        foreach (var child in (element.Children ?? []).OfType<GraphicalUiElement>())
        {
            // Rows and cells have no name of their own; commands address them through their list.
            Inspect(
                child,
                string.IsNullOrEmpty(child.Name) || _grids.Any(g => g.Describe(child) is not null)
                    ? $"{name}:{index}"
                    : child.Name,
                scale,
                inside
            );
            index++;
        }

        if (name.EndsWith("Back", StringComparison.Ordinal) && inside.Count == 0)
        {
            into.Add(Node(element, name, UiNode.Backdrop, string.Empty, scale));
        }
        else if (inside.Count > 0)
        {
            into.Add(Node(element, name, UiNode.Group, string.Empty, scale) with { Children = inside });
        }
    }

    private static UiNode Node(GraphicalUiElement element, string name, string kind, string text, int scale) =>
        new(
            name,
            kind,
            text,
            (int)(element.AbsoluteLeft * scale),
            (int)(element.AbsoluteTop * scale),
            (int)(element.AbsoluteWidth * scale),
            (int)(element.AbsoluteHeight * scale)
        );
}
