using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Progression;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class ProgressionServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new LevelRewardSystem(
                ZoneServiceLookup.Require<TradeRegistry>(services),
                ZoneServiceLookup.Optional<IItemHistoryJournal>(services)
            ))
            .AddSystem<LevelingSystem>()
            .View(Effective)
            .View(Level)
            .ResendWhenChanged<ProgressionState, ShownLevel>()
            // The stats a player sees include what is equipped, so new equipment is a new progression.
            .ResendWhenChanged<EquipmentState, ProgressionState>()
            .SendEvent(static (in ExperienceAwardedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity))
            .SendEvent(static (in LevelUpEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }

    private static ShownLevel? Level(in ViewContext context)
    {
        var world = context.Zone.World;
        // The owner already has its whole progression.
        return !context.IsOwner && world.Has<ProgressionState>(context.Entity)
            ? new ShownLevel(world.Read<ProgressionState>(context.Entity).Level)
            : null;
    }

    // Each attribute is the class base plus spent points plus equipment, which is what combat and the vital
    // pools use.
    private static ProgressionState? Effective(in ViewContext context)
    {
        var world = context.Zone.World;
        if (!world.Has<ProgressionState>(context.Entity))
        {
            return null;
        }

        var progression = world.Read<ProgressionState>(context.Entity);
        if (!world.Has<PlayerProfile>(context.Entity))
        {
            return progression;
        }

        var equipment = world.Has<EquipmentState>(context.Entity)
            ? world.Read<EquipmentState>(context.Entity)
            : default;
        var profile = world.Read<PlayerProfile>(context.Entity);
        return DerivedVitals.TryResolveAttributes(
            context.Zone.Content,
            profile,
            progression,
            equipment,
            out var attributes
        )
            ? progression with
            {
                Strength = attributes.Strength,
                Endurance = attributes.Endurance,
                Intelligence = attributes.Intelligence,
                Agility = attributes.Agility,
                Will = attributes.Will,
                CustomStats = DerivedVitals.ResolveCustomStats(context.Zone.Content, progression, equipment, profile),
            }
            : progression;
    }
}
