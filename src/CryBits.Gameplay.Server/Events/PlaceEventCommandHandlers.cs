using CryBits.Content.Definitions.Events;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Quests;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Events;

internal sealed class QuestCommandHandler : IEventCommandHandler<QuestCommand>
{
    public EventCommandResult Run(in EventCommandContext context, QuestCommand command)
    {
        if (context.World.Has<VitalPools>(context.Actor) && context.World.Read<VitalPools>(context.Actor).IsDead)
        {
            return EventCommandResult.HoldInPlace();
        }

        var system = context.System;
        var actor = context.Actor;
        if (!command.Finish)
        {
            if (
                QuestHandIn.TryPrepareStart(
                    in system,
                    actor,
                    command.Quest,
                    context.Variables,
                    context.Parties,
                    out var started,
                    out _,
                    context.Day,
                    context.QuestHistory
                )
            )
            {
                QuestHandIn.Commit(in system, actor, null, started, 0, context.Items);
            }

            return EventCommandResult.Next;
        }

        if (
            QuestHandIn.TryPrepareFinish(
                in system,
                actor,
                command.Quest,
                context.Reservations,
                context.Variables,
                context.Parties,
                out var inventory,
                out var log,
                out var experience,
                out var reason,
                context.Day,
                context.QuestHistory
            )
        )
        {
            QuestHandIn.Commit(in system, actor, inventory, log, experience, context.Items);
        }
        else if (reason is CommandRejectionReason.InventoryFull or CommandRejectionReason.ReservationConflict)
        {
            // Worth telling: making room lets the next use hand it in.
            EventRefusals.Reject(in context, 0, reason);
        }

        return EventCommandResult.Next;
    }
}

internal sealed class ShopCommandHandler : IEventCommandHandler<ShopCommand>
{
    public EventCommandResult Run(in EventCommandContext context, ShopCommand command)
    {
        if (
            !context.Places.TryOpen(
                "shop",
                context.SystemContext,
                context.Actor,
                command.Shop.Value,
                EntityHandle.None,
                out var reason
            )
        )
        {
            EventRefusals.Reject(in context, 0, reason);
        }

        return EventCommandResult.Next;
    }
}

internal sealed class CraftingCommandHandler : IEventCommandHandler<CraftingCommand>
{
    public EventCommandResult Run(in EventCommandContext context, CraftingCommand command)
    {
        _ = context.Places.TryOpen(
            "crafting",
            context.SystemContext,
            context.Actor,
            command.Station.Value,
            EntityHandle.None,
            out _
        );
        return EventCommandResult.Next;
    }
}

internal sealed class BankCommandHandler : IEventCommandHandler<BankCommand>
{
    public EventCommandResult Run(in EventCommandContext context, BankCommand command)
    {
        _ = context.Places.TryOpen(
            "bank",
            context.SystemContext,
            context.Actor,
            command.Bank.Value,
            EntityHandle.None,
            out _
        );
        return EventCommandResult.Next;
    }
}
