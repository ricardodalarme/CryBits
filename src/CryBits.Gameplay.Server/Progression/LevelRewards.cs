using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Progression;

/// <summary>Pays the class rewards of the levels a character reached, each one completely or not at all.</summary>
internal static class LevelRewards
{
    /// <summary>Records that the rewards above <paramref name="previousLevel"/> are owed.</summary>
    internal static void Owe(
        in SystemContext context,
        EntityHandle handle,
        ClassDefinition definition,
        int previousLevel,
        int level
    )
    {
        if (context.World.Has<PendingLevelReward>(handle) && context.World.Read<PendingLevelReward>(handle).Level > 0)
        {
            return;
        }

        if (context.World.Has<PendingLevelReward>(handle))
        {
            previousLevel = Math.Max(previousLevel, context.World.Read<PendingLevelReward>(handle).Rewarded);
        }

        if (TryFindNext(definition, previousLevel + 1, level, out var first))
        {
            Set(context, handle, new PendingLevelReward(first.Level));
        }
    }

    /// <summary>
    /// Pays every owed reward up to the character's level, stopping at the first one whose items do not fit.
    /// </summary>
    internal static void Deliver(
        in SystemContext context,
        EntityHandle handle,
        IInventoryReservationQuery? reservations
    )
    {
        var world = context.World;
        var pending = world.Read<PendingLevelReward>(handle);
        var profile = world.Read<PlayerProfile>(handle);
        if (!context.Content.Definitions.Classes.TryGet(profile.Class, out var definition))
        {
            return;
        }

        var level = world.Read<ProgressionState>(handle).Level;
        var next = pending.Level;
        while (TryFindNext(definition, next, level, out var reward))
        {
            if (!TryPay(context, handle, reward, reservations))
            {
                if (!pending.Told)
                {
                    context.Events?.Emit(
                        new CommandRejectedEvent(handle, 0, CommandRejectionReason.RewardWaiting, context.Tick.Tick)
                    );
                }

                Set(context, handle, new PendingLevelReward(reward.Level, Told: true));
                return;
            }

            next = reward.Level + 1;
        }

        Set(context, handle, default);
    }

    private static bool TryFindNext(ClassDefinition definition, int from, int to, out LevelRewardDefinition reward)
    {
        reward = null!;
        foreach (var candidate in definition.LevelRewards)
        {
            if (candidate.Level >= from && candidate.Level <= to && (reward is null || candidate.Level < reward.Level))
            {
                reward = candidate;
            }
        }

        return reward is not null;
    }

    private static bool TryPay(
        in SystemContext context,
        EntityHandle handle,
        LevelRewardDefinition reward,
        IInventoryReservationQuery? reservations
    )
    {
        var world = context.World;
        var hasBag = world.Has<InventoryState>(handle);
        var bag = hasBag ? world.Read<InventoryState>(handle) : default;
        var changed = false;
        foreach (var effect in reward.Effects)
        {
            if (
                effect is not GiveItemEffect give
                || give.Amount <= 0
                || !context.Content.Definitions.Items.TryGet(give.Item, out _)
            )
            {
                continue;
            }

            if (
                !hasBag
                || InventoryOperations.TryAdd(
                    context.Content,
                    bag,
                    give.Item,
                    give.Amount,
                    reservations,
                    world.Entities.Key(handle),
                    out var next
                ) != InventoryFailure.None
            )
            {
                return false;
            }

            bag = next;
            changed = true;
        }

        if (changed)
        {
            using var write = world.Write<InventoryState>(handle);
            write.Value = bag;
        }

        if (reward.StatPoints > 0)
        {
            using var write = world.Write<ProgressionState>(handle);
            write.Value = write.Value with
            {
                StatPoints = DerivedVitals.SaturatingAdd(write.Value.StatPoints, reward.StatPoints),
            };
        }

        foreach (var effect in reward.Effects)
        {
            if (effect is not GiveItemEffect)
            {
                context.Commands?.Add(new EffectRequest(handle, handle, effect));
            }
        }

        return true;
    }

    private static void Set(in SystemContext context, EntityHandle handle, PendingLevelReward value)
    {
        var world = context.World;
        if (!world.Has<PendingLevelReward>(handle))
        {
            world.Add(handle, value);
            return;
        }

        value = value with { Rewarded = world.Read<PendingLevelReward>(handle).Rewarded };
        if (world.Read<PendingLevelReward>(handle) != value)
        {
            using var write = world.Write<PendingLevelReward>(handle);
            write.Value = value;
        }
    }
}
