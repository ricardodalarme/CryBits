using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Gathering;

/// <summary>What a player is gathering right now. Moving or being hit ends it.</summary>
/// <param name="Node">The spot in the world.</param>
/// <param name="Spot">What kind of spot it is; empty when nothing is being gathered.</param>
/// <param name="StartTick">When the running gathering started, or zero before the server accepts it.</param>
/// <param name="FinishTick">When it is done.</param>
/// <param name="Map">The map the player stands on.</param>
/// <param name="At">Where the player stands.</param>
[Component("rpg.gathering_job", SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly record struct GatheringJob(
    EntityHandle Node,
    ContentId<GatheringDefinition> Spot,
    long StartTick,
    long FinishTick,
    MapId Map,
    WorldPosition At) : IPlaceBound<GatheringJob>, IClientForm<GatheringJob>
{
    /// <summary>The handle of the spot is the server's own.</summary>
    public static GatheringJob ForClients(GatheringJob value) => value with { Node = EntityHandle.None };

    /// <inheritdoc />
    public static GatheringJob AtNewPlace(GatheringJob value) => default;

    /// <summary>Whether something is being gathered or about to be.</summary>
    public bool IsWorking => !Spot.IsEmpty;
}

/// <summary>How worn out one spot in the world is. Only the server knows it.</summary>
/// <param name="Used">How many of its uses are gone.</param>
/// <param name="BackTick">When an empty spot is full again, or zero while it is not empty.</param>
[Component("rpg.gathering_node")]
public readonly record struct GatheringNode(int Used, long BackTick);
