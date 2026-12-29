using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Crafting;

/// <summary>Opens and closes crafting stations through the shared place registry.</summary>
public sealed class CraftingPlaceHandler : IPlaceHandler
{
    /// <summary>The place name for crafting stations.</summary>
    public const string PlaceName = "crafting";

    /// <inheritdoc />
    public string Name => PlaceName;

    /// <inheritdoc />
    public Type SessionComponent => typeof(CraftingSession);

    /// <inheritdoc />
    public bool IsOpen(World world, EntityHandle actor) =>
        world.Has<CraftingSession>(actor) && world.Read<CraftingSession>(actor).IsOpen;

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
        if (speaker.Station is not { } station || NpcSight.Apart(context.World, actor, npc))
        {
            return false;
        }

        return CraftingSystem.Open(context.World, context.Content, actor, station);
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
        return CraftingSystem.Open(
            context.World,
            context.Content,
            actor,
            new ContentId<CraftingStationDefinition>(targetId)
        );
    }

    /// <inheritdoc />
    public void Close(in SystemContext context, EntityHandle actor)
    {
        using (var write = context.World.Write<CraftingSession>(actor))
        {
            write.Value = default;
        }

        context.Events?.Emit(new CraftingClosedEvent(actor, context.Tick.Tick));
    }
}
