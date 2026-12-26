using CryBits.Contracts.Characters;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Progression;
using CryBits.Simulation.Common;
using CryBits.Core.Ids;
using CryBits.Simulation.Effects;
using CryBits.Simulation.Scheduling;
using ProgressionComponent = CryBits.Contracts.Progression.ProgressionState;

namespace CryBits.Simulation.Progression;

/// <summary>Pays the class rewards that levelling up recorded as owed.</summary>
/// <remarks>
/// It runs before the effect system in the same phase, because the commands of a tick do not live into the
/// next one. A reward whose items do not fit stays owed and is tried again every tick.
/// </remarks>
[System(
    Name = SystemNames.LevelRewards,
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(PlayerProfile),
        typeof(ProgressionComponent),
        typeof(InventoryState),
        typeof(PendingLevelReward),
    ],
    Writes = [typeof(ProgressionComponent), typeof(InventoryState), typeof(PendingLevelReward)],
    RunsAfter = [SystemNames.Dialogue, SystemNames.Inventory],
    Before = [typeof(EffectSystem)],
    Cadence = 1)]
public sealed class LevelRewardSystem : ISystem
{
    private readonly IInventoryReservationQuery? _reservations;
    private readonly List<EntityHandle> _owed = [];

    /// <summary>Creates the system for a game without trading.</summary>
    public LevelRewardSystem()
    {
    }

    /// <summary>Creates the system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam consulted when a level reward adds items, or <see langword="null"/> when
    /// no trade domain reserves slots.
    /// </param>
    public LevelRewardSystem(IInventoryReservationQuery? reservations) => _reservations = reservations;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        _owed.Clear();
        foreach (var handle in context.World.Query<PlayerProfile, PendingLevelReward>())
        {
            if (context.World.Read<PendingLevelReward>(handle).Level > 0)
            {
                _owed.Add(handle);
            }
        }

        foreach (var handle in _owed)
        {
            LevelRewards.Deliver(context, handle, _reservations);
        }
    }
}
