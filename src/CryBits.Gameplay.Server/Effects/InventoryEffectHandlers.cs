using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>Adds an item stack into the target's inventory through the shared inventory operations.</summary>
internal sealed class GiveItemEffectHandler : IEffectHandler<GiveItemEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, GiveItemEffect effect)
    {
        if (
            effect.Amount <= 0
            || !context.World.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return null;
        }

        var owner = context.World.Entities.Key(context.Target);
        return
            InventoryOperations.TryAdd(
                context.Content,
                context.Bag,
                effect.Item,
                effect.Amount,
                context.Reservations,
                owner,
                out var next
            ) == InventoryFailure.None
            ? Keep(context, next)
            : CommandRejectionReason.InventoryFull;
    }

    private static CommandRejectionReason? Keep(in EffectCheckContext context, InventoryState next)
    {
        context.Keep(next);
        return null;
    }

    /// <inheritdoc />
    public bool Apply(EffectContext context, GiveItemEffect effect)
    {
        var world = context.World;
        if (
            effect.Amount <= 0
            || !world.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return false;
        }

        var change = context.Items.Begin(context.Change, context.Target);
        if (!change.Give(effect.Item, effect.Amount))
        {
            return false;
        }

        return context.Items.Commit(context.Change, in change, ItemHistoryReasons.Effect) == InventoryFailure.None;
    }
}

/// <summary>Removes an item stack from the target's inventory, all-or-nothing.</summary>
internal sealed class TakeItemEffectHandler : IEffectHandler<TakeItemEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, TakeItemEffect effect)
    {
        if (
            effect.Amount <= 0
            || !context.World.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return null;
        }

        var owner = context.World.Entities.Key(context.Target);
        if (
            InventoryOperations.TryRemove(
                context.Content,
                context.Bag,
                effect.Item,
                effect.Amount,
                context.Reservations,
                owner,
                out var next
            ) != InventoryFailure.None
        )
        {
            return CommandRejectionReason.InvalidState;
        }

        context.Keep(next);
        return null;
    }

    /// <inheritdoc />
    public bool Apply(EffectContext context, TakeItemEffect effect)
    {
        var world = context.World;
        if (
            effect.Amount <= 0
            || !world.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return false;
        }

        var change = context.Items.Begin(context.Change, context.Target);
        if (!change.Take(effect.Item, effect.Amount))
        {
            return false;
        }

        return context.Items.Commit(context.Change, in change, ItemHistoryReasons.Effect) == InventoryFailure.None;
    }
}
