using CryBits.Content.Definitions;

namespace CryBits.Content.Maps;

/// <summary>
/// The sparse gameplay payload of one authored tile.
/// </summary>
/// <remarks>
/// <para>
/// Attributes exist only for tiles that carry gameplay meaning; a tile without an attribute is the
/// absence of the entry, not an all-default instance. <see cref="Empty"/> is the all-default value
/// and is useful when a caller needs a non-null payload, but authors should omit it from a chunk's
/// attribute table.
/// </para>
/// <para>
/// The attribute combines the classic blocked, warp, spawn, light, and trigger markers of the legacy
/// model into a single immutable record. Collision for movement lives in
/// <see cref="CollisionMask"/>; <see cref="Blocked"/> is the authoring marker that the compiler
/// folds into that mask.
/// </para>
/// <para>
/// <see cref="Warp"/> and <see cref="Spawn"/> are a per-tile mirror of the canonical authored
/// <see cref="MapDefinition.Warps"/>, <see cref="MapDefinition.Spawns"/>, and
/// <see cref="MapDefinition.Npcs"/> collections. The content compiler materializes the mirror from
/// those arrays so runtime collision and spawn lookup can answer from a tile without scanning the
/// definition; authoring tools edit the definition collections, never the mirror.
/// </para>
/// </remarks>
public sealed record TileAttribute
{
    /// <summary>The largest radius of a tile light, in tiles.</summary>
    public const int MaxLightRadius = 16;

    private readonly int _light;
    private readonly string? _trigger;

    /// <summary>The all-default attribute: walkable, no warp, no spawn, no light, and no trigger.</summary>
    public static TileAttribute Empty { get; } = new();

    /// <summary>Gets a value indicating whether the tile is authored as blocked.</summary>
    public bool Blocked { get; init; }

    /// <summary>Whether a walkway of the raised floor crosses the tile. The ground below keeps its own walls.</summary>
    public bool Bridge { get; init; }

    /// <summary>Whether the tile is stairs between the ground and the bridge tiles that touch it.</summary>
    public bool Stairs { get; init; }

    /// <summary>The warp applied when an actor steps on the tile, or <see langword="null"/> when none.</summary>
    public WarpTarget? Warp { get; init; }

    /// <summary>The spawn point hosted by the tile, or <see langword="null"/> when none.</summary>
    public SpawnPoint? Spawn { get; init; }

    /// <summary>The radius in tiles of the light on this tile. Zero emits no light.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or above <see cref="MaxLightRadius"/>.</exception>
    public int Light
    {
        get => _light;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxLightRadius);
            _light = value;
        }
    }

    /// <summary>The colour of the light, or <see langword="null"/> for the warm default of a lamp.</summary>
    public LookTint? LightColor { get; init; }

    /// <summary>Whether the light wavers like a flame.</summary>
    public bool LightFlickers { get; init; }

    /// <summary>
    /// The trigger name raised when an actor steps on the tile, or <see langword="null"/> when none.
    /// The empty string is normalized to <see langword="null"/>.
    /// </summary>
    public string? Trigger
    {
        get => _trigger;
        init => _trigger = string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>Returns <see langword="true"/> when the attribute carries no payload.</summary>
    public bool IsEmpty => !Blocked && !Bridge && !Stairs && Warp is null && Spawn is null && _light == 0 && _trigger is null;
}
