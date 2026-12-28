using System.Globalization;
using System.Text;

namespace CryBits.Client.Interface;

/// <summary>Writes a <see cref="UiNode"/> tree as text and finds what a player would see as broken.</summary>
public static class UiReport
{
    // Rounding and one-pixel borders are not defects.
    private const int Slack = 2;
    private const int MostProblems = 30;

    /// <summary>The widgets, one per line, indented by what holds them.</summary>
    /// <param name="nodes">The top nodes.</param>
    /// <returns>The text.</returns>
    public static string Describe(IReadOnlyList<UiNode> nodes)
    {
        var text = new StringBuilder();
        foreach (var node in nodes)
        {
            Describe(node, 0, text);
        }

        return text.ToString();
    }

    /// <summary>
    /// Widgets and texts that leave the window or their panel, or lie over each other.
    /// </summary>
    /// <param name="nodes">The top nodes.</param>
    /// <param name="width">The window width.</param>
    /// <param name="height">The window height.</param>
    /// <returns>One line per problem.</returns>
    public static IReadOnlyList<string> Problems(IReadOnlyList<UiNode> nodes, int width, int height)
    {
        var shown = new List<(UiNode Node, UiNode? Panel)>();
        var panels = new List<UiNode>();
        foreach (var node in nodes)
        {
            Collect(node, null, shown, panels);
        }

        var problems = new List<string>();
        foreach (var (node, panel) in shown)
        {
            if (node.X < -Slack || node.Y < -Slack || node.Right > width + Slack || node.Bottom > height + Slack)
            {
                problems.Add($"{Label(node)} is partly outside the window");
            }

            if (panel is not null && !Holds(panel, node))
            {
                problems.Add($"{Label(node)} spills out of {panel.Name}");
            }
        }

        for (var first = 0; first < panels.Count; first++)
        {
            for (var second = first + 1; second < panels.Count; second++)
            {
                if (Cross(panels[first], panels[second]))
                {
                    problems.Add($"{panels[first].Name} and {panels[second].Name} overlap");
                }
            }
        }

        for (var first = 0; first < shown.Count; first++)
        {
            var (node, panel) = shown[first];
            for (var second = first + 1; second < shown.Count; second++)
            {
                var (other, otherPanel) = shown[second];

                // Widgets of two overlapping panels are already covered by the panel line.
                if (panel?.Name == otherPanel?.Name && Cross(node, other))
                {
                    problems.Add($"{Label(node)} overlaps {Label(other)}");
                }
            }

            if (panel is null)
            {
                foreach (var covering in panels.Where(p => Cross(p, node)))
                {
                    problems.Add($"{Label(node)} and {covering.Name} overlap");
                }
            }
        }

        return problems.Count <= MostProblems
            ? problems
            : [.. problems.Take(MostProblems), $"and {problems.Count - MostProblems} more"];
    }

    // A panel is a group with a backdrop; its bounds are the backdrop's, under the group's name.
    private static void Collect(UiNode node, UiNode? panel, List<(UiNode, UiNode?)> shown, List<UiNode> panels)
    {
        if (node.Children.FirstOrDefault(static child => child.Kind == UiNode.Backdrop) is { } back)
        {
            panel = back with { Name = node.Name };
            panels.Add(panel);
        }

        // Bars sit behind their own captions on purpose.
        var content = node.Kind switch
        {
            UiNode.Group or UiNode.Backdrop or "ProgressBar" => false,
            "Button" or "TextBox" or "PasswordBox" => true,
            _ => node.Text.Length > 0,
        };
        if (content && node.Width > 0 && node.Height > 0)
        {
            shown.Add((node, panel));
        }

        foreach (var child in node.Children)
        {
            Collect(child, panel, shown, panels);
        }
    }

    private static bool Holds(UiNode outer, UiNode inner) =>
        inner.X >= outer.X - Slack
        && inner.Y >= outer.Y - Slack
        && inner.Right <= outer.Right + Slack
        && inner.Bottom <= outer.Bottom + Slack;

    private static bool Cross(UiNode a, UiNode b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > Slack
        && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > Slack;

    private static string Label(UiNode node)
    {
        var text = node.Text.ReplaceLineEndings(" ");
        text = text.Length > 30 ? text[..30] + "…" : text;
        var name = node.Name.Length > 0 ? node.Name : node.Kind;
        return text.Length > 0 ? $"{name} \"{text}\"" : name;
    }

    private static void Describe(UiNode node, int depth, StringBuilder text)
    {
        if (node.Kind == UiNode.Backdrop)
        {
            return;
        }

        text.Append(' ', depth * 2).Append(node.Kind).Append(' ').Append(node.Name);
        if (node.Text.Length > 0)
        {
            text.Append(" \"").Append(node.Text.ReplaceLineEndings(" / ")).Append('"');
        }

        text.Append(CultureInfo.InvariantCulture, $" at {node.X},{node.Y} {node.Width}x{node.Height}")
            .Append(node.Enabled ? string.Empty : " disabled")
            .Append(node.Focused ? " focused" : string.Empty)
            .AppendLine();
        foreach (var child in node.Children)
        {
            Describe(child, depth + 1, text);
        }
    }
}
