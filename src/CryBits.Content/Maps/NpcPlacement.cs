using CryBits.Content.Definitions;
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
/// The placement references the NPC definition by identity; resolving the reference and validating
/// the range are content-validation concerns.
/// </para>
/// </remarks>
public sealed record NpcPlacement
{
    /// <summary>The <see cref="RespawnSeconds"/> value that inherits the NPC definition.</summary>
    public const int InheritedRespawnSeconds = -1;

    /// <summary>Creates an NPC placement.</summary>
    /// <param name="npc">The referenced NPC definition.</param>
    /// <param name="position">The tile the NPC spawns on.</param>
    /// <param name="respawnSeconds">
    /// The respawn delay override in seconds, or <see cref="InheritedRespawnSeconds"/> to inherit the
    /// definition's delay.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="respawnSeconds"/> is negative and is not <see cref="InheritedRespawnSeconds"/>.
    /// </exception>
    public NpcPlacement(ContentId<NpcDefinition> npc, TilePosition position, int respawnSeconds = InheritedRespawnSeconds)
    {
        if (respawnSeconds < InheritedRespawnSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(respawnSeconds),
                respawnSeconds,
                FormattableString.Invariant(
                    $"A placement respawn delay must be {InheritedRespawnSeconds} to inherit or a non-negative number of seconds."));
        }

        Npc = npc;
        Position = position;
        RespawnSeconds = respawnSeconds;
    }

    /// <summary>The referenced NPC definition.</summary>
    public ContentId<NpcDefinition> Npc { get; }

    /// <summary>The tile the NPC spawns on.</summary>
    public TilePosition Position { get; }

    /// <summary>
    /// The respawn delay override in seconds, or <see cref="InheritedRespawnSeconds"/> to inherit
    /// <see cref="NpcDefinition.RespawnSeconds"/>.
    /// </summary>
    public int RespawnSeconds { get; }

    /// <summary>Returns <see langword="true"/> when the placement inherits the definition's respawn delay.</summary>
    public bool InheritsRespawn => RespawnSeconds == InheritedRespawnSeconds;

    /// <summary>Resolves the effective respawn delay for a placement.</summary>
    /// <param name="definition">The NPC definition the placement references.</param>
    /// <returns>
    /// <see cref="RespawnSeconds"/> when it is non-negative; otherwise
    /// <paramref name="definition"/>'s <see cref="NpcDefinition.RespawnSeconds"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="definition"/> is <see langword="null"/>.</exception>
    public int ResolveRespawnSeconds(NpcDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return RespawnSeconds >= 0 ? RespawnSeconds : definition.RespawnSeconds;
    }
}
