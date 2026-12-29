using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>The local player reached a new level of a profession.</summary>
public sealed record ProfessionLevelRaised : ClientEvent
{
    /// <summary>Creates a profession-level event.</summary>
    public static ProfessionLevelRaised Create(
        ulong serverTick,
        EntityKey entity,
        ContentId<ProfessionDefinition> profession,
        int level
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            ProfessionId = profession,
            Level = level,
        };

    /// <summary>The profession.</summary>
    public ContentId<ProfessionDefinition> ProfessionId { get; init; }

    /// <summary>The new level.</summary>
    public int Level { get; init; }
}
