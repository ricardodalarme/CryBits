using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Bank;

/// <summary>Opens and closes banks through the shared place registry.</summary>
/// <param name="vaults">Optional bank vault coordinator released when closing.</param>
public sealed class BankPlaceHandler(IBankVaults? vaults = null) : IPlaceHandler
{
    /// <summary>The place name for banks.</summary>
    public const string PlaceName = "bank";

    /// <inheritdoc />
    public string Name => PlaceName;

    /// <inheritdoc />
    public Type SessionComponent => typeof(BankSession);

    /// <inheritdoc />
    public bool IsOpen(World world, EntityHandle actor) =>
        world.Has<BankSession>(actor) && world.Read<BankSession>(actor).IsOpen;

    /// <inheritdoc />
    public bool TryOpenFromNpc(
        in SystemContext context,
        EntityHandle actor,
        EntityHandle npc,
        NpcDefinition speaker,
        out CommandRejectionReason refusal
    )
    {
        refusal = CommandRejectionReason.InvalidState;
        if (
            speaker.Bank is not { } bank
            || NpcSight.Apart(context.World, actor, npc)
            || context.World.Read<Position>(actor).Floor != context.World.Read<Position>(npc).Floor
            || context.World.Read<Position>(actor).World.DistanceSquared(context.World.Read<Position>(npc).World)
                > (long)ShopSystem.InteractionRange * ShopSystem.InteractionRange
        )
        {
            return false;
        }

        return BankSystem.Open(context.World, context.Content, actor, bank);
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
        refusal = CommandRejectionReason.InvalidState;
        return BankSystem.Open(context.World, context.Content, actor, new ContentId<BankDefinition>(targetId));
    }

    /// <inheritdoc />
    public void Close(in SystemContext context, EntityHandle actor)
    {
        vaults?.Release(context.World.Entities.Key(actor));
        using (var write = context.World.Write<BankSession>(actor))
        {
            write.Value = default;
        }

        context.Events?.Emit(new BankClosedEvent(actor, context.Tick.Tick));
    }
}
