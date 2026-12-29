using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Shops;

/// <summary>Opens and closes shops through the shared place registry.</summary>
/// <param name="variables">The variable store for shop conditions.</param>
/// <param name="parties">The party registry for shop conditions.</param>
/// <param name="day">The game day clock.</param>
/// <param name="stage">Optional event stage so shops opened by events know the active event.</param>
public sealed class ShopPlaceHandler(
    VariableStore? variables = null,
    PartyRegistry? parties = null,
    IGameDay? day = null,
    EventStage? stage = null
) : IPlaceHandler
{
    /// <summary>The place name for shops.</summary>
    public const string PlaceName = "shop";

    /// <inheritdoc />
    public string Name => PlaceName;

    /// <inheritdoc />
    public Type SessionComponent => typeof(ShopSession);

    /// <inheritdoc />
    public bool IsOpen(World world, EntityHandle actor) =>
        world.Has<ShopSession>(actor) && world.Read<ShopSession>(actor).IsOpen;

    /// <inheritdoc />
    public bool TryOpenFromNpc(
        in SystemContext context,
        EntityHandle actor,
        EntityHandle npc,
        NpcDefinition speaker,
        out CommandRejectionReason refusal
    )
    {
        if (speaker.Shop is null)
        {
            refusal = CommandRejectionReason.InvalidState;
            return false;
        }

        if (
            !ShopSystem.TryOpen(
                context.World,
                context.Content,
                actor,
                npc,
                out refusal,
                WorldTime.Hour(context),
                variables,
                parties,
                context.Tick,
                day
            )
        )
        {
            return false;
        }

        context.Events?.Emit(
            new ShopOpenedEvent(actor, context.World.Read<ShopSession>(actor).Shop, context.Tick.Tick)
        );
        return true;
    }

    /// <inheritdoc />
    public bool TryOpen(
        in SystemContext context,
        EntityHandle actor,
        Guid targetId,
        EntityHandle source,
        out CommandRejectionReason refusal
    )
    {
        var shop = new ContentId<ShopDefinition>(targetId);
        var opened = source.IsNone
            ? ShopSystem.TryOpenCounter(
                context.World,
                context.Content,
                actor,
                shop,
                stage ?? new EventStage(),
                out refusal,
                WorldTime.Hour(context),
                variables,
                parties,
                context.Tick,
                day
            )
            : ShopSystem.TryOpen(
                context.World,
                context.Content,
                actor,
                source,
                out refusal,
                WorldTime.Hour(context),
                variables,
                parties,
                context.Tick,
                day
            );
        if (!opened)
        {
            return false;
        }

        context.Events?.Emit(
            new ShopOpenedEvent(actor, context.World.Read<ShopSession>(actor).Shop, context.Tick.Tick)
        );
        return true;
    }

    /// <inheritdoc />
    public void Close(in SystemContext context, EntityHandle actor) => ShopSystem.Close(context.World, actor);
}
