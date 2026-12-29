using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Math;

namespace CryBits.Content.Maps.Areas;

/// <summary>
/// One directed warp edge of a map's warp graph, optionally gated by shared <see cref="Condition"/>s.
/// </summary>
public readonly record struct WarpEdge
{
    private readonly ImmutableArray<Condition> _conditions;

    /// <summary>Creates a warp edge with optional conditions.</summary>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <param name="target">The destination of the warp.</param>
    /// <param name="conditions">Optional shared conditions that must hold to pass through this warp or door.</param>
    public WarpEdge(TilePosition from, WarpTarget target, ImmutableArray<Condition> conditions = default)
    {
        From = from;
        Target = target;
        _conditions = ContentArrays.Normalize(conditions);
    }

    /// <summary>The tile that triggers the warp.</summary>
    public TilePosition From { get; init; }

    /// <summary>The destination of the warp.</summary>
    public WarpTarget Target { get; init; }

    /// <summary>Shared conditions that must hold for a character to pass through this warp or door.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get => _conditions.IsDefault ? [] : _conditions;
        init => _conditions = ContentArrays.Normalize(value);
    }
}
