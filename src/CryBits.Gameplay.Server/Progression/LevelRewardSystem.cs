using CryBits.Core.Ids;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Progression;

/// <summary>Pays the class rewards that levelling up recorded as owed.</summary>
/// <remarks>
/// It runs before the effect system in the same phase, because the commands of a tick do not live into the
/// next one. A reward whose items do not fit stays owed and is tried again every tick.
/// </remarks>
[System(
    Name = "rpg.level_rewards",
    Phase = SystemPhase.Simulation,
    Reads = [typeof(PlayerProfile), typeof(ProgressionState), typeof(InventoryState), typeof(PendingLevelReward)],
    Writes = [typeof(ProgressionState), typeof(InventoryState), typeof(PendingLevelReward)],
    RunsAfter = ["rpg.dialogue", "rpg.inventory"],
    RunsBefore = ["rpg.effects"],
    Cadence = 1
)]
public sealed class LevelRewardSystem : ISystem
{
    private readonly ItemChanges _items;
    private readonly List<EntityHandle> _owed = [];

    /// <summary>Creates the system for a game without trading.</summary>
    public LevelRewardSystem()
        : this(null) { }

    /// <summary>Creates the system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam consulted when a level reward adds items, or <see langword="null"/> when
    /// no trade domain reserves slots.
    /// </param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    public LevelRewardSystem(IInventoryReservationQuery? reservations, IItemHistoryJournal? history = null)
    {
        _items = new ItemChanges(reservations, history);
    }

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
            LevelRewards.Deliver(context, handle, _items);
        }
    }
}
