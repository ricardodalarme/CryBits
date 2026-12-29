using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>
/// What a handler reads when checking one effect of an action before any of the action's effects apply.
/// The bag of the target is the planned one, so several item effects in one action check together.
/// </summary>
public readonly ref struct EffectCheckContext
{
    private readonly Dictionary<EntityHandle, InventoryState> _bags;

    internal EffectCheckContext(
        in SystemContext system,
        IInventoryReservationQuery? reservations,
        ItemChanges items,
        Dictionary<EntityHandle, InventoryState> bags,
        in EffectRequest request,
        EntityHandle recipient,
        Effect effect
    )
    {
        World = system.World;
        _bags = bags;
        Content = system.Content;
        Tick = system.Tick;
        Reservations = reservations;
        Items = items;
        Source = request.Source;
        Target = recipient;
        Effect = effect;
    }

    /// <summary>The world the action would change.</summary>
    public World World { get; }

    /// <summary>The content pinned for the tick.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>The timing context of the tick.</summary>
    public TickContext Tick { get; }

    /// <summary>The trade reservation seam, or <see langword="null"/> when there is none.</summary>
    public IInventoryReservationQuery? Reservations { get; }

    /// <summary>The item owner effects use to give, take and move items.</summary>
    public ItemChanges Items { get; }

    /// <summary>The entity the action is credited to, or <see cref="EntityHandle.None"/>.</summary>
    public EntityHandle Source { get; }

    /// <summary>The entity this effect would reach.</summary>
    public EntityHandle Target { get; }

    /// <summary>The effect after its formula was resolved.</summary>
    public Effect Effect { get; }

    /// <summary>The bag of <see cref="Target"/> as the earlier effects of the action left it.</summary>
    public InventoryState Bag =>
        _bags.TryGetValue(Target, out var planned) ? planned
        : World.Has<InventoryState>(Target) ? World.Read<InventoryState>(Target)
        : default;

    /// <summary>Keeps the bag after this effect, so the next effect of the action sees it.</summary>
    /// <param name="bag">The new bag.</param>
    public void Keep(InventoryState bag) => _bags[Target] = bag;
}
