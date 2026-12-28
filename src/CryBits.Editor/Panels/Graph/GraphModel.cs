using System.Collections.Immutable;
using Avalonia;

namespace CryBits.Editor.Panels.Graph;

/// <summary>One way out of a node.</summary>
/// <param name="Text">What the row says.</param>
/// <param name="Target">The node it leads to, or <see langword="null"/>.</param>
public sealed record GraphPort(string Text, string? Target);

/// <summary>One box of a graph.</summary>
/// <param name="Id">The identity links and positions use; unique in its graph.</param>
/// <param name="Title">The heading, badges included.</param>
/// <param name="Text">The body, shown in at most three lines.</param>
/// <param name="Ports">The ways out, one row each.</param>
/// <param name="Marked">Whether the box is drawn with a dashed outline. The title must say why.</param>
/// <param name="CanAddPort">Whether the box offers to add one more way out.</param>
public sealed record GraphNode(
    string Id,
    string Title,
    string Text,
    ImmutableArray<GraphPort> Ports,
    bool Marked = false,
    bool CanAddPort = false
)
{
    /// <summary>The width of every box.</summary>
    public const double Width = 270;

    /// <summary>The height of the heading.</summary>
    public const double TitleHeight = 30;

    /// <summary>The height of the body.</summary>
    public const double TextHeight = 60;

    /// <summary>The height of one port row.</summary>
    public const double PortHeight = 28;

    /// <summary>The height of the box, so links and layout need no measuring.</summary>
    public double Height => TitleHeight + TextHeight + ((Ports.Length + (CanAddPort ? 1 : 0)) * PortHeight) + 8;

    /// <summary>Where the link of a port starts, from the top of the box.</summary>
    public static double PortOffset(int port) => TitleHeight + TextHeight + (port * PortHeight) + (PortHeight / 2);

    /// <summary>Whether two boxes look the same, so the drawn one can stay.</summary>
    public bool SameAs(GraphNode other) =>
        Id == other.Id
        && Title == other.Title
        && Text == other.Text
        && Marked == other.Marked
        && CanAddPort == other.CanAddPort
        && Ports.SequenceEqual(other.Ports);
}

/// <summary>Places boxes in columns, each one step further from where the graph starts.</summary>
public static class GraphLayout
{
    private const double ColumnGap = 90;
    private const double RowGap = 36;

    /// <summary>
    /// The place of every node. Those reachable from <paramref name="roots"/> come first; the rest are put
    /// below them.
    /// </summary>
    public static Dictionary<string, Point> Arrange(IReadOnlyList<GraphNode> nodes, IEnumerable<string> roots)
    {
        var byId = nodes.ToDictionary(static node => node.Id, StringComparer.Ordinal);
        var places = new Dictionary<string, Point>(StringComparer.Ordinal);
        var bottom = Place(roots.Where(byId.ContainsKey), 0);

        // What no root reaches: each remaining island starts its own block underneath.
        var targeted = nodes
            .Where(node => !places.ContainsKey(node.Id))
            .SelectMany(static node => node.Ports.Select(port => port.Target == node.Id ? null : port.Target))
            .ToHashSet();
        foreach (var node in nodes.OrderBy(node => targeted.Contains(node.Id) ? 1 : 0))
        {
            if (!places.ContainsKey(node.Id))
            {
                bottom = Place([node.Id], bottom + RowGap);
            }
        }

        return places;

        double Place(IEnumerable<string> start, double top)
        {
            var queue = new Queue<(string Id, int Column)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in start)
            {
                if (!places.ContainsKey(id) && seen.Add(id))
                {
                    queue.Enqueue((id, 0));
                }
            }

            var heights = new List<double>();
            var lowest = top;
            while (queue.TryDequeue(out var next))
            {
                var node = byId[next.Id];
                while (heights.Count <= next.Column)
                {
                    heights.Add(top);
                }

                places[node.Id] = new Point(next.Column * (GraphNode.Width + ColumnGap), heights[next.Column]);
                heights[next.Column] += node.Height + RowGap;
                lowest = Math.Max(lowest, heights[next.Column]);
                foreach (var port in node.Ports)
                {
                    if (
                        port.Target is { } target
                        && byId.ContainsKey(target)
                        && !places.ContainsKey(target)
                        && seen.Add(target)
                    )
                    {
                        queue.Enqueue((target, next.Column + 1));
                    }
                }
            }

            return lowest;
        }
    }
}
