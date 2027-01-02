using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Content.Pipeline.Maps;

/// <summary>
/// Changes to the tile layers of a map, shared by the editor and the content tools. All but
/// <see cref="Remove"/> change only the layer list; <see cref="MapLayer.Problem"/> says whether the result is allowed.
/// </summary>
public static class MapLayerEditing
{
    /// <summary>A layer the map does not have yet, with a free id and, unless one is given, a free name.</summary>
    /// <param name="definition">The map the layer is for.</param>
    /// <param name="kind">Whether it is drawn below or above characters.</param>
    /// <param name="name">Its name.</param>
    public static MapLayer New(MapDefinition definition, MapLayerKind kind, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var used = definition.Layers.Select(static layer => layer.Id.Value).ToHashSet();
        var id = used.Count == 0 ? 1 : used.Max() + 1;
        if (id > byte.MaxValue)
        {
            id = Enumerable.Range(1, byte.MaxValue).First(candidate => !used.Contains((byte)candidate));
        }

        return new MapLayer(new MapLayerId((byte)id), name?.Trim() ?? FreeName(definition, kind), kind);
    }

    /// <summary>The map with a layer added on top of its kind, or right above another layer.</summary>
    /// <param name="definition">The map.</param>
    /// <param name="layer">The layer to add.</param>
    /// <param name="above">The layer it goes above.</param>
    public static MapDefinition Add(MapDefinition definition, MapLayer layer, MapLayerId? above = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var index = above is { } other ? IndexOf(definition, other) : -1;
        return definition with
        {
            Layers = index < 0 ? definition.Layers.Add(layer) : definition.Layers.Insert(index + 1, layer),
        };
    }

    /// <summary>
    /// The map with the name or kind of one layer replaced. A layer that changes kind lands next to the
    /// characters: at the bottom of the fringe layers, or on top of the ground layers.
    /// </summary>
    /// <param name="definition">The map.</param>
    /// <param name="layer">The changed layer, found by its id.</param>
    public static MapDefinition Change(MapDefinition definition, MapLayer layer)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(layer);
        var index = IndexOf(definition, layer.Id);
        if (index < 0)
        {
            return definition;
        }

        var layers = definition.Layers;
        if (layers[index].Kind == layer.Kind)
        {
            return definition with { Layers = layers.SetItem(index, layer) };
        }

        var others = layers.RemoveAt(index);
        var at = others.Length;
        for (var other = 0; other < others.Length; other++)
        {
            if (others[other].Kind == layer.Kind)
            {
                at = layer.Kind == MapLayerKind.Fringe ? other : other + 1;
                if (layer.Kind == MapLayerKind.Fringe)
                {
                    break;
                }
            }
        }

        return definition with
        {
            Layers = others.Insert(at, layer),
        };
    }

    /// <summary>
    /// Renames a layer, switches its kind and moves it one step, all in one new map. Parts that are
    /// <see langword="null"/> stay as they are, and <paramref name="updated"/> has the same layers as
    /// <paramref name="definition"/> when nothing changes.
    /// </summary>
    /// <param name="definition">The map.</param>
    /// <param name="id">The layer, which the map has.</param>
    /// <param name="name">The new name.</param>
    /// <param name="kind">The new kind.</param>
    /// <param name="moveUp">Moves the layer up or down among the layers of its kind, after the other changes.</param>
    /// <param name="updated">The changed map.</param>
    /// <param name="problem">Why the change is not allowed.</param>
    /// <returns><see langword="false"/> when the change is not allowed; nothing of it applies then.</returns>
    public static bool TryUpdate(
        MapDefinition definition,
        MapLayerId id,
        string? name,
        MapLayerKind? kind,
        bool? moveUp,
        out MapDefinition updated,
        [NotNullWhen(false)] out string? problem
    )
    {
        ArgumentNullException.ThrowIfNull(definition);
        var layer = definition.Layers[IndexOf(definition, id)];
        var changed = layer with { Name = name?.Trim() ?? layer.Name, Kind = kind ?? layer.Kind };
        updated = Change(definition, changed);
        problem = MapLayer.Problem(updated.Layers);
        if (problem is null && moveUp is { } up)
        {
            if (Move(updated, id, up) is { } moved)
            {
                updated = moved;
            }
            else
            {
                problem = $"'{changed.Name}' already is the {(up ? "top" : "bottom")} layer of its kind.";
            }
        }

        if (problem is null)
        {
            return true;
        }

        updated = definition;
        return false;
    }

    /// <summary>Why a layer cannot be deleted, or <see langword="null"/> when it can.</summary>
    /// <param name="definition">The map.</param>
    /// <param name="id">The layer to delete.</param>
    public static string? RemovalProblem(MapDefinition definition, MapLayerId id)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return MapLayer.Problem([.. definition.Layers.Where(layer => layer.Id != id)]);
    }

    /// <summary>
    /// The map with a layer moved up or down among the layers of its kind, or <see langword="null"/> when it
    /// already is the top or bottom one.
    /// </summary>
    /// <param name="definition">The map.</param>
    /// <param name="id">The layer to move.</param>
    /// <param name="up">Toward the top of the drawing.</param>
    public static MapDefinition? Move(MapDefinition definition, MapLayerId id, bool up)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var layers = definition.Layers;
        var from = IndexOf(definition, id);
        if (from < 0)
        {
            return null;
        }

        var step = up ? 1 : -1;
        for (var to = from + step; to >= 0 && to < layers.Length; to += step)
        {
            if (layers[to].Kind == layers[from].Kind)
            {
                return definition with { Layers = layers.SetItem(to, layers[from]).SetItem(from, layers[to]) };
            }
        }

        return null;
    }

    /// <summary>
    /// The edits that delete a layer and everything painted on it. Apply them together, so one undo brings both
    /// back.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="id">The layer to delete.</param>
    public static ImmutableArray<WorkspaceEdit> Remove(MapContent map, MapLayerId id)
    {
        ArgumentNullException.ThrowIfNull(map);
        var definition = map.Definition;
        return
        [
            new SetMapEdit(definition.Id, definition with { Layers = [.. definition.Layers.Where(l => l.Id != id)] }),
            .. map
                .Chunks.Values.Where(chunk => chunk.Tiles.ContainsKey(id))
                .OrderBy(static chunk => chunk.Coord.X)
                .ThenBy(static chunk => chunk.Coord.Y)
                .Select(chunk => new RemoveChunkLayerEdit(definition.Id, chunk.Coord, id)),
        ];
    }

    private static int IndexOf(MapDefinition definition, MapLayerId id)
    {
        for (var index = 0; index < definition.Layers.Length; index++)
        {
            if (definition.Layers[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    private static string FreeName(MapDefinition definition, MapLayerKind kind)
    {
        var first = kind == MapLayerKind.Ground ? "Ground" : "Fringe";
        var name = first;
        for (
            var number = 2;
            definition.Layers.Any(layer => string.Equals(layer.Name, name, StringComparison.OrdinalIgnoreCase));
            number++
        )
        {
            name = FormattableString.Invariant($"{first} {number}");
        }

        return name;
    }
}
