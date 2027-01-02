using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CryBits.Content.Maps;

/// <summary>Where a map layer is drawn.</summary>
public enum MapLayerKind : byte
{
    /// <summary>Below every character.</summary>
    Ground = 0,

    /// <summary>Above every character.</summary>
    Fringe = 1,
}

/// <summary>
/// The identity of a layer inside its map. Tiles are stored under it, so renaming, reordering or changing the kind
/// of a layer never touches them.
/// </summary>
/// <param name="Value">1 through 255; zero names no layer.</param>
[JsonConverter(typeof(MapLayerIdJsonConverter))]
public readonly record struct MapLayerId(byte Value) : IComparable<MapLayerId>
{
    /// <inheritdoc />
    public int CompareTo(MapLayerId other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One tile layer of a map. The order of <see cref="MapDefinition.Layers"/> is the draw order within a kind.</summary>
/// <param name="Id">The identity the tiles are stored under.</param>
/// <param name="Name">What the game maker calls it, unique within the map.</param>
/// <param name="Kind">Whether it is drawn below or above characters.</param>
public sealed record MapLayer(MapLayerId Id, string Name, MapLayerKind Kind)
{
    /// <summary>The most layers of one kind a map can have.</summary>
    public const int MaxPerKind = 8;

    /// <summary>The longest layer name.</summary>
    public const int MaxNameLength = 40;

    /// <summary>The layers of a new map.</summary>
    public static ImmutableArray<MapLayer> Defaults { get; } =
    [new(new MapLayerId(1), "Ground", MapLayerKind.Ground), new(new MapLayerId(2), "Fringe", MapLayerKind.Fringe)];

    /// <summary>Why a layer list cannot belong to a map, or <see langword="null"/> when it can.</summary>
    /// <param name="layers">The layers of one map.</param>
    public static string? Problem(ImmutableArray<MapLayer> layers)
    {
        if (layers.IsDefault)
        {
            layers = [];
        }

        var ids = new HashSet<MapLayerId>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var layer in layers)
        {
            if (layer.Id.Value == 0 || !ids.Add(layer.Id))
            {
                return "Every layer needs its own id from 1 to 255.";
            }

            if (
                string.IsNullOrWhiteSpace(layer.Name)
                || layer.Name.Length > MaxNameLength
                || layer.Name.Trim() != layer.Name
                || layer.Name.Any(char.IsControl)
            )
            {
                return FormattableString.Invariant($"A layer name is 1 to {MaxNameLength} characters, not padded.");
            }

            if (!names.Add(layer.Name))
            {
                return $"Two layers are named '{layer.Name}'.";
            }

            if (!Enum.IsDefined(layer.Kind))
            {
                return $"The layer '{layer.Name}' has no valid kind.";
            }
        }

        foreach (var kind in Enum.GetValues<MapLayerKind>())
        {
            var count = layers.Count(layer => layer.Kind == kind);
            var name = kind == MapLayerKind.Ground ? "ground" : "fringe";
            if (count == 0)
            {
                return $"A map needs at least one {name} layer.";
            }

            if (count > MaxPerKind)
            {
                return FormattableString.Invariant($"A map has at most {MaxPerKind} {name} layers.");
            }
        }

        return null;
    }
}

internal sealed class MapLayerIdJsonConverter : JsonConverter<MapLayerId>
{
    public override MapLayerId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetByte(out var value)
            ? new MapLayerId(value)
            : throw new JsonException("A layer id is a number from 1 to 255.");

    public override void Write(Utf8JsonWriter writer, MapLayerId value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}
