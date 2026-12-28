using System.Text.Json;
using Avalonia;

namespace CryBits.Editor.Panels.Graph;

/// <summary>
/// Where the maker put the boxes of a graph: editor data in <c>editor/graphs/</c> of the game folder.
/// </summary>
/// <remarks>
/// The compiler never reads it, so it is not part of the bundle. The files do not end in <c>.json</c>,
/// so writing one is not taken for a change to the game.
/// </remarks>
public static class GraphLayoutStore
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    /// <summary>The file of one graph.</summary>
    public static string FileOf(string project, Guid graph) =>
        Path.Combine(project, "editor", "graphs", FormattableString.Invariant($"{graph:D}.layout"));

    /// <summary>The saved places; none when the file is missing or cannot be read.</summary>
    public static Dictionary<string, Point> Load(string? project, Guid graph)
    {
        var places = new Dictionary<string, Point>(StringComparer.Ordinal);
        if (project is null)
        {
            return places;
        }

        try
        {
            var file = FileOf(project, graph);
            if (
                File.Exists(file)
                && JsonSerializer.Deserialize<Dictionary<string, double[]>>(File.ReadAllText(file)) is { } saved
            )
            {
                foreach (var (id, at) in saved)
                {
                    if (at is [var x, var y])
                    {
                        places[id] = new Point(x, y);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // Places are a convenience; the boxes are arranged again.
        }

        return places;
    }

    /// <summary>Writes the places. A folder that cannot be written does not stop editing.</summary>
    public static void Save(string? project, Guid graph, IReadOnlyDictionary<string, Point> places)
    {
        if (project is null)
        {
            return;
        }

        try
        {
            var file = FileOf(project, graph);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var sorted = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var (id, at) in places)
            {
                sorted[id] = [Math.Round(at.X), Math.Round(at.Y)];
            }

            File.WriteAllText(file, JsonSerializer.Serialize(sorted, Format) + "\n");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // As above.
        }
    }
}
