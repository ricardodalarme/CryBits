using System.Collections.Immutable;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// One NPC placement on a map, with an optional per-placement respawn override.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="RespawnSeconds"/> is either <see cref="InheritedRespawnSeconds"/> (-1), which inherits
/// <see cref="NpcDefinition.RespawnSeconds"/>, or a non-negative number of seconds that overrides
/// the definition for this placement only. Placements never fork the NPC definition.
/// </para>
/// <para>
/// The placement references the NPC definition by identity. <see cref="ResolveRespawnSeconds"/>
/// requires the definition to carry the placement's <see cref="Npc"/> identity and throws when it does
/// not, so a mismatched definition cannot silently supply another NPC's delay. Resolving the reference
/// and validating the range are otherwise content-validation concerns.
/// </para>
/// </remarks>
public sealed record NpcPlacement
{
    /// <summary>The <see cref="RespawnSeconds"/> value that inherits the NPC definition.</summary>
    public const int InheritedRespawnSeconds = -1;

    /// <summary>The most NPCs one placement keeps alive.</summary>
    public const int MaxCount = 64;

    /// <summary>The farthest from its tile a placement puts NPCs.</summary>
    public const int MaxRadius = 32;

    /// <summary>The largest weight of one kind.</summary>
    public const int MaxWeight = 1000;

    /// <summary>Creates an NPC placement.</summary>
    /// <param name="npc">The referenced NPC definition.</param>
    /// <param name="position">The tile the NPC spawns on.</param>
    /// <param name="respawnSeconds">
    /// The respawn delay override in seconds, or <see cref="InheritedRespawnSeconds"/> to inherit the
    /// definition's delay.
    /// </param>
    /// <param name="world">
    /// The exact world position inside or near the tile, or <see langword="null"/> for the tile center.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="respawnSeconds"/> is negative and is not <see cref="InheritedRespawnSeconds"/>.
    /// </exception>
    public NpcPlacement(
        ContentId<NpcDefinition> npc,
        TilePosition position,
        int respawnSeconds = InheritedRespawnSeconds,
        WorldPosition? world = null
    )
    {
        if (respawnSeconds < InheritedRespawnSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(respawnSeconds),
                respawnSeconds,
                FormattableString.Invariant(
                    $"A placement respawn delay must be {InheritedRespawnSeconds} to inherit or a non-negative number of seconds."
                )
            );
        }

        Npc = npc;
        Position = position;
        RespawnSeconds = respawnSeconds;
        World = world;
    }

    /// <summary>The referenced NPC definition.</summary>
    public ContentId<NpcDefinition> Npc { get; }

    /// <summary>The tile the NPC spawns on.</summary>
    public TilePosition Position { get; }

    /// <summary>The exact world position inside the tile, or <see langword="null"/> for the tile center.</summary>
    public WorldPosition? World { get; }

    /// <summary>
    /// The respawn delay override in seconds, or <see cref="InheritedRespawnSeconds"/> to inherit
    /// <see cref="NpcDefinition.RespawnSeconds"/>.
    /// </summary>
    public int RespawnSeconds { get; }

    /// <summary>How far from the tile the NPCs appear; zero is the tile itself.</summary>
    public int Radius { get; init; }

    /// <summary>
    /// Where a calm NPC walks when night falls, returning by day; <see langword="null"/> to stay.
    /// </summary>
    public TilePosition? NightPosition { get; init; }

    /// <summary>How many are kept alive by day.</summary>
    public int Count { get; init; } = 1;

    /// <summary>How many are kept alive by night, or <see langword="null"/> for as many as by day.</summary>
    public int? NightCount { get; init; }

    /// <summary>How often <see cref="Npc"/> is chosen, compared with <see cref="Others"/>.</summary>
    public int Weight { get; init; } = 1;

    /// <summary>More kinds that appear here besides <see cref="Npc"/>.</summary>
    public ImmutableArray<SpawnChoice> Others
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>The most NPCs alive at any time of day.</summary>
    public int Slots => Math.Max(Count, NightCount ?? Count);

    /// <summary>Whether the numbered NPC of this placement is kept alive now.</summary>
    /// <param name="slot">The number of the NPC, from zero.</param>
    /// <param name="night">Whether it is night.</param>
    /// <returns><see langword="true"/> when it should be alive.</returns>
    public bool Keeps(int slot, bool night) => slot < (night ? NightCount ?? Count : Count);

    /// <summary>Whether a kind may appear here.</summary>
    /// <param name="npc">The kind.</param>
    /// <returns><see langword="true"/> when it is <see cref="Npc"/> or one of <see cref="Others"/>.</returns>
    public bool Includes(ContentId<NpcDefinition> npc) => npc == Npc || Others.Any(other => other.Npc == npc);

    /// <summary>Returns <see langword="true"/> when the placement inherits the definition's respawn delay.</summary>
    public bool InheritsRespawn => RespawnSeconds == InheritedRespawnSeconds;

    /// <summary>Resolves the effective respawn delay for a placement.</summary>
    /// <param name="definition">The NPC definition the placement references.</param>
    /// <returns>
    /// <see cref="RespawnSeconds"/> when it is non-negative; otherwise
    /// <paramref name="definition"/>'s <see cref="NpcDefinition.RespawnSeconds"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="definition"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="definition"/>'s identity differs from <see cref="Npc"/>. The placement and the
    /// definition must describe the same NPC.
    /// </exception>
    public int ResolveRespawnSeconds(NpcDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (definition.Id != Npc)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"The NPC definition '{definition.Id.Value:D}' does not match the placement NPC '{Npc.Value:D}'."
                ),
                nameof(definition)
            );
        }

        return RespawnSeconds >= 0 ? RespawnSeconds : definition.RespawnSeconds;
    }
}

/// <summary>One more kind of NPC a placement may bring, and how often.</summary>
/// <param name="Npc">The kind.</param>
/// <param name="Weight">How often it is chosen, compared with the other kinds.</param>
public readonly record struct SpawnChoice(ContentId<NpcDefinition> Npc, int Weight);
