using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Math;

namespace CryBits.Content.Maps.Areas;

/// <summary>The kind of behaviour a rectangular map area carries.</summary>
public enum MapAreaKind : byte
{
    /// <summary>Sends an entity that enters to a target map and position.</summary>
    Warp = 0,

    /// <summary>Raises its trigger name when an entity enters.</summary>
    Event = 1,

    /// <summary>Marks a safe rectangle when an entity enters.</summary>
    Safe = 2,

    /// <summary>A roof: a player inside sees no weather and no daylight.</summary>
    Indoors = 3,
}

/// <summary>
/// A rectangular area of a map in world units that need not align to the tile grid.
/// </summary>
/// <remarks>
/// An area has a map-local identifier, a world rectangle, and behaviour chosen by <see cref="Kind"/>:
/// a warp target, an event trigger name, or nothing for a safe area. A named area also works as a
/// destination for an event move route.
/// </remarks>
public sealed record MapArea
{
    /// <summary>Creates a rectangular map area.</summary>
    /// <param name="id">The map-local identifier, one or greater.</param>
    /// <param name="kind">The behaviour of the area.</param>
    /// <param name="rect">The world rectangle of the area.</param>
    /// <param name="name">The optional place name used by event move routes.</param>
    /// <param name="trigger">The event trigger name for an event area.</param>
    /// <param name="warp">The warp destination for a warp area.</param>
    /// <param name="conditions">Optional shared conditions that must hold to trigger this area.</param>
    public MapArea(
        int id,
        MapAreaKind kind,
        WorldRect rect,
        string? name = null,
        string? trigger = null,
        WarpTarget? warp = null,
        ImmutableArray<Condition> conditions = default
    )
    {
        if (id < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "A map area identifier must be one or greater.");
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentException("The map area kind is not defined.", nameof(kind));
        }

        if (rect.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(nameof(rect), rect, "A map area needs a positive width and height.");
        }

        Id = id;
        Kind = kind;
        Rect = rect;
        Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        Trigger = string.IsNullOrWhiteSpace(trigger) ? null : trigger.Trim();
        Warp = warp;
        Conditions = ContentArrays.Normalize(conditions);
    }

    /// <summary>The map-local identifier, one or greater.</summary>
    public int Id { get; }

    /// <summary>The behaviour of the area.</summary>
    public MapAreaKind Kind { get; }

    /// <summary>The world rectangle of the area.</summary>
    public WorldRect Rect { get; }

    /// <summary>The optional place name, or <see langword="null"/> when the area is unnamed.</summary>
    public string? Name { get; }

    /// <summary>The event trigger name, or <see langword="null"/> for other kinds.</summary>
    public string? Trigger { get; }

    /// <summary>The warp destination, or <see langword="null"/> for other kinds.</summary>
    public WarpTarget? Warp { get; }

    /// <summary>Shared conditions that must hold for a character to trigger this area.</summary>
    public ImmutableArray<Condition> Conditions { get; }
}
