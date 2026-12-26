using CryBits.Contracts.Modules;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Hotbar;

/// <summary>
/// The authoritative quick-access system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="HotbarSlot"/> deliberately carries no slot index: its position inside
/// <see cref="HotbarState"/> is the index, and the binding only names the item and the kind of storage it
/// resolves against. The system therefore resolves a binding by item identity, taking the first matching
/// slot in ascending slot order, which is deterministic and survives an inventory reorder.
/// </para>
/// <para>
/// Using a binding never mutates the inventory or the equipment here. An inventory binding is translated
/// into a <see cref="UseItem"/> and an equipment binding into an <see cref="UnequipItem"/>, both
/// with the original client sequence. The commands are appended to the tick's command buffer before the
/// inventory and equipment systems run, because the graph orders this system before
/// <c>InventorySystem</c>. That is the same-tick route the contract requires; there is no
/// one-tick delay and no second decision point.
/// </para>
/// <para>
/// A binding may also carry <see cref="SlotType.Hotbar"/>. That value would make a binding refer to the
/// hotbar itself, which has no use action and could recurse, so it is rejected.
/// </para>
/// <para>
/// Assignment and removal are exposed as static helpers instead of commands because W3-B froze the
/// command set before this package and defines only <see cref="UseHotbar"/>. A later package adds
/// the wire command and calls these helpers; nothing is invented in the contract surface here. Both
/// helpers mutate the world through a scoped write and are tick-thread-only: they must be called from an
/// ingress or lifecycle system that runs inside the scheduler, never from a transport callback. W7-D is
/// responsible for marshalling a disconnect into that tick boundary.
/// </para>
/// <para>
/// The system is stateless between ticks, allocates nothing per command, uses no LINQ, and holds no
/// static mutable state.
/// </para>
/// </remarks>
[System(
    Name = "rpg.hotbar",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(HotbarState),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(VitalPools),
    ],
    Writes = [typeof(HotbarState)],
    RunsAfter = ["rpg.vitals_regen"],
    RunsBefore = ["rpg.inventory"],
    Cadence = 1)]
public sealed class HotbarSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var binds = commands.Get<PlayerCommand<BindHotbar>>();
        for (var index = 0; index < binds.Length; index++)
        {
            Bind(context, binds[index]);
        }

        var uses = commands.Get<PlayerCommand<UseHotbar>>();
        for (var index = 0; index < uses.Length; index++)
        {
            Use(context, uses[index]);
        }
    }

    /// <summary>Binds an item the entity currently owns to one hotbar position.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="actor">The entity that owns the hotbar.</param>
    /// <param name="hotbarSlot">The zero-based hotbar position.</param>
    /// <param name="item">The item identity to bind; it must not be empty.</param>
    /// <param name="type">The storage the binding resolves against; not <see cref="SlotType.Hotbar"/>.</param>
    /// <param name="reason">
    /// <see cref="CommandRejectionReason.InvalidState"/> on success; otherwise the reason nothing changed.
    /// </param>
    /// <returns><see langword="true"/> when the binding was stored.</returns>
    /// <remarks>
    /// A binding must name an item the entity actually owns, either in an inventory slot or, for an
    /// equipment binding, in an equipment slot. Binding an item the entity does not own would let the
    /// hotbar address an item that is not there; the use path would then reject every press.
    /// </remarks>
    public static bool TryAssign(
        World world,
        EntityHandle actor,
        int hotbarSlot,
        ContentId<ItemDefinition> item,
        SlotType type,
        out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor) || !world.Has<HotbarState>(actor) || item.IsEmpty)
        {
            return false;
        }

        if (IsDead(world, actor))
        {
            return false;
        }

        if ((uint)hotbarSlot >= HotbarState.Capacity)
        {
            reason = CommandRejectionReason.OutOfRange;
            return false;
        }

        if (!Enum.IsDefined(type) || type == SlotType.Hotbar)
        {
            return false;
        }

        var owned = type == SlotType.Inventory
            ? HasInventoryItem(world, actor, item)
            : HasEquipmentItem(world, actor, item);

        if (!owned)
        {
            return false;
        }

        var binding = new HotbarSlot(item, type);
        if (world.Read<HotbarState>(actor).Get(hotbarSlot).Equals(binding))
        {
            return true;
        }

        using var write = world.Write<HotbarState>(actor);
        write.Value = write.Value.With(hotbarSlot, binding);
        reason = CommandRejectionReason.InvalidState;
        return true;
    }

    /// <summary>Clears one hotbar position.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="actor">The entity that owns the hotbar.</param>
    /// <param name="hotbarSlot">The zero-based hotbar position to clear.</param>
    /// <param name="reason">
    /// <see cref="CommandRejectionReason.InvalidState"/> on success; otherwise the reason nothing changed.
    /// </param>
    /// <returns><see langword="true"/> when the position was cleared.</returns>
    /// <remarks>
    /// A dead actor is rejected with the same rule as <see cref="TryAssign"/>, and clearing an already
    /// empty position is a successful no-op that does not bump the component revision.
    /// </remarks>
    public static bool TryUnassign(
        World world,
        EntityHandle actor,
        int hotbarSlot,
        out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor) || !world.Has<HotbarState>(actor))
        {
            return false;
        }

        if (IsDead(world, actor))
        {
            return false;
        }

        if ((uint)hotbarSlot >= HotbarState.Capacity)
        {
            reason = CommandRejectionReason.OutOfRange;
            return false;
        }

        if (world.Read<HotbarState>(actor).Get(hotbarSlot).IsEmpty)
        {
            return true;
        }

        using var write = world.Write<HotbarState>(actor);
        write.Value = write.Value.With(hotbarSlot, HotbarSlot.Empty);
        return true;
    }

    /// <summary>Binds or clears one position on the player's request.</summary>
    private static void Bind(in SystemContext context, in PlayerCommand<BindHotbar> command)
    {
        var world = context.World;
        CommandRejectionReason reason;

        if (command.Command.InventorySlot == BindHotbar.Clear)
        {
            if (!TryUnassign(world, command.Actor, command.Command.HotbarSlot, out reason))
            {
                Reject(context, command.Actor, command.Sequence, reason);
            }

            return;
        }

        var item = world.Entities.IsAlive(command.Actor) && world.Has<InventoryState>(command.Actor)
            ? world.Read<InventoryState>(command.Actor).GetSlot(command.Command.InventorySlot).Item
            : default;

        if (!TryAssign(world, command.Actor, command.Command.HotbarSlot, item, SlotType.Inventory, out reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
        }
    }

    /// <summary>Resolves one binding and appends the matching use or unequip request.</summary>
    private static void Use(in SystemContext context, in PlayerCommand<UseHotbar> command)
    {
        var world = context.World;

        if (!world.Entities.IsAlive(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        if (!world.Has<HotbarState>(command.Actor)
            || !world.Has<InventoryState>(command.Actor)
            || !world.Has<EquipmentState>(command.Actor)
            || IsDead(world, command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if ((uint)command.Command.HotbarSlot >= context.Content.Rules.Sizes.HotbarSlots)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRange);
            return;
        }

        var binding = world.Read<HotbarState>(command.Actor).Get(command.Command.HotbarSlot);
        if (binding.IsEmpty)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var commands = context.Commands;
        if (commands is null)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        switch (binding.Type)
        {
            case SlotType.Inventory:
                {
                    var inventorySlot = FindInventorySlot(world, command.Actor, binding.Item);
                    if (inventorySlot < 0)
                    {
                        Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                        return;
                    }

                    commands.Add(new PlayerCommand<UseItem>(command.Actor, command.Sequence, new UseItem(inventorySlot)));
                    return;
                }

            case SlotType.Equipment:
                {
                    var equipmentSlot = FindEquipmentSlot(world, command.Actor, binding.Item);
                    if (equipmentSlot is null)
                    {
                        Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                        return;
                    }

                    commands.Add(new PlayerCommand<UnequipItem>(command.Actor, command.Sequence, new UnequipItem(equipmentSlot.Value, UnequipItem.NoSlotIndex)));
                    return;
                }

            default:
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
        }
    }

    /// <summary>Finds the first inventory slot holding the bound item.</summary>
    private static int FindInventorySlot(
        World world,
        EntityHandle actor,
        ContentId<ItemDefinition> item)
    {
        var inventory = world.Read<InventoryState>(actor);
        var slots = inventory.Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Finds the first equipment slot holding the bound item.</summary>
    private static EquipmentSlot? FindEquipmentSlot(
        World world,
        EntityHandle actor,
        ContentId<ItemDefinition> item)
    {
        var equipment = world.Read<EquipmentState>(actor);
        var slots = equipment.Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
            {
                return (EquipmentSlot)index;
            }
        }

        return null;
    }

    /// <summary>Determines whether an inventory slot holds the item.</summary>
    private static bool HasInventoryItem(
        World world,
        EntityHandle actor,
        ContentId<ItemDefinition> item)
    {
        if (!world.Has<InventoryState>(actor))
        {
            return false;
        }

        return FindInventorySlot(world, actor, item) >= 0;
    }

    /// <summary>Determines whether an equipment slot holds the item.</summary>
    private static bool HasEquipmentItem(
        World world,
        EntityHandle actor,
        ContentId<ItemDefinition> item)
    {
        if (!world.Has<EquipmentState>(actor))
        {
            return false;
        }

        return FindEquipmentSlot(world, actor, item) is not null;
    }

    /// <summary>Determines whether the entity is dead.</summary>
    private static bool IsDead(World world, EntityHandle actor) =>
        world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead;

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
