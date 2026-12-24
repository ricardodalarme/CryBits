using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;

namespace CryBits.Networking.Messages;

/// <summary>One tick of movement input. Heading 0 stands.</summary>
[Message("rpg.move")]
public readonly partial record struct Move(uint Actor, uint Sequence, byte Heading, MovementMode Mode);

/// <summary>Swing; a zero target swings the way the actor faces.</summary>
[Message("rpg.attack")]
public readonly partial record struct Attack(uint Actor, uint Sequence, uint Target);

/// <summary>Use an inventory slot.</summary>
[Message("rpg.use_item")]
public readonly partial record struct UseItem(uint Actor, uint Sequence, int InventorySlot);

/// <summary>Trigger a hotbar binding.</summary>
[Message("rpg.use_hotbar")]
public readonly partial record struct UseHotbar(uint Actor, uint Sequence, int HotbarSlot);

/// <summary>Equip the item of a slot.</summary>
[Message("rpg.equip")]
public readonly partial record struct Equip(uint Actor, uint Sequence, int InventorySlot);

/// <summary>Unequip one slot.</summary>
[Message("rpg.unequip")]
public readonly partial record struct Unequip(uint Actor, uint Sequence, EquipmentSlot Slot, int SlotIndex = -1);

/// <summary>Drop from a slot.</summary>
[Message("rpg.drop_item")]
public readonly partial record struct DropItem(uint Actor, uint Sequence, int InventorySlot, int Amount);

/// <summary>Pick up a ground item.</summary>
[Message("rpg.pickup_item")]
public readonly partial record struct PickupItem(uint Actor, uint Sequence, uint GroundItem);

/// <summary>Buy from a shop.</summary>
[Message("rpg.shop_buy")]
public readonly partial record struct ShopBuy(uint Actor, uint Sequence, Guid Shop, Guid Item, int Amount);

/// <summary>Sell to a shop.</summary>
[Message("rpg.shop_sell")]
public readonly partial record struct ShopSell(uint Actor, uint Sequence, Guid Shop, Guid Item, int Amount);

/// <summary>One chat line.</summary>
[Message("rpg.chat")]
public readonly partial record struct Chat(uint Actor, uint Sequence, ChatChannel Channel, string Message, string TargetName) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(Message, 256) ?? MessageLimits.Text(TargetName, 64);
}

/// <summary>Invite to the party.</summary>
[Message("rpg.party_invite")]
public readonly partial record struct PartyInvite(uint Actor, uint Sequence, uint Target);

/// <summary>Accept an invitation.</summary>
[Message("rpg.party_accept")]
public readonly partial record struct PartyAccept(uint Actor, uint Sequence, uint Leader);

/// <summary>Leave the party.</summary>
[Message("rpg.party_leave")]
public readonly partial record struct PartyLeave(uint Actor, uint Sequence);

/// <summary>Invite to a trade.</summary>
[Message("rpg.trade_invite")]
public readonly partial record struct TradeInvite(uint Actor, uint Sequence, uint Target);

/// <summary>Offer items in a trade.</summary>
[Message("rpg.trade_offer")]
public readonly partial record struct TradeOffer(uint Actor, uint Sequence, uint Target, int InventorySlot, int Amount);

/// <summary>Confirm a trade, naming the offer version the client saw (-1 to confirm the current one).</summary>
[Message("rpg.trade_confirm")]
public readonly partial record struct TradeConfirm(uint Actor, uint Sequence, uint Target, int Version = -1);

/// <summary>Cancel a trade.</summary>
[Message("rpg.trade_cancel")]
public readonly partial record struct TradeCancel(uint Actor, uint Sequence, uint Target);

/// <summary>Spend a stat point.</summary>
[Message("rpg.allocate_stat")]
public readonly partial record struct AllocateStat(uint Actor, uint Sequence, AttributeKind Attribute, string Stat = "");

/// <summary>Talk to or use an entity.</summary>
[Message("rpg.interact")]
public readonly partial record struct Interact(uint Actor, uint Sequence, uint Target);

/// <summary>Move units between inventory slots.</summary>
[Message("rpg.move_item")]
public readonly partial record struct MoveItem(uint Actor, uint Sequence, int FromSlot, int ToSlot, int Amount);

/// <summary>Bind an inventory item to the hotbar; slot -1 clears.</summary>
[Message("rpg.bind_hotbar")]
public readonly partial record struct BindHotbar(uint Actor, uint Sequence, int HotbarSlot, int InventorySlot);

/// <summary>Answer the open conversation node, or leave it with choice -1.</summary>
[Message("rpg.dialogue_choose")]
public readonly partial record struct DialogueChoose(uint Actor, uint Sequence, int Node, int Choice);

/// <summary>Use the map event with this index.</summary>
[Message("rpg.dialogue_choose")]
public readonly partial record struct EventInteract(uint Actor, uint Sequence, int Placement);

/// <summary>Read on, or answer, the line a map event shows.</summary>
[Message("rpg.dialogue_choose")]
public readonly partial record struct EventAnswer(uint Actor, uint Sequence, int Step, int Choice);

/// <summary>Cancel (right-click remove) a beneficial active status effect.</summary>
[Message("rpg.cancel_status")]
public readonly partial record struct CancelStatus(uint Actor, uint Sequence, Guid StatusId);

/// <summary>Cast a known spell; a target of zero means none.</summary>
[Message("rpg.cast_spell")]
public readonly partial record struct CastSpell(uint Actor, uint Sequence, Guid SpellId, uint Target);

/// <summary>Put a known spell on a hotbar position.</summary>
[Message("rpg.bind_spell")]
public readonly partial record struct BindSpell(uint Actor, uint Sequence, int HotbarSlot, Guid SpellId);
