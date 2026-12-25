using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Contracts;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Events;
using CryBits.Contracts.Modules;

namespace CryBits.Networking.Messages;

/// <summary>An accepted chat line.</summary>
[Message("rpg.chat_message")]
public readonly partial record struct ChatMessage(uint Sender, ChatChannel Channel, string Message, ulong Tick) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(Message, 256);
}

/// <summary>Damage applied (or hit outcome such as miss, dodge, block, immune, shield absorb, or heal).</summary>
[Message("rpg.damage_dealt")]
public readonly partial record struct DamageDealt(
    uint Attacker,
    uint Victim,
    int Amount,
    bool Critical,
    ulong Tick,
    HitOutcome Outcome = HitOutcome.Normal,
    int ShieldAbsorbed = 0,
    DamageSource Source = DamageSource.Swing);

/// <summary>A spell was started, cast, interrupted or learned.</summary>
[Message("rpg.spell_notice")]
public readonly partial record struct SpellNotice(uint Caster, uint Target, Guid SpellId, byte Kind, ulong Tick);

/// <summary>A map event showed or played something.</summary>
[Message("rpg.event_cue")]
public readonly partial record struct EventCue(
    uint Entity,
    Guid EventId,
    int Page,
    int Step,
    ulong Tick,
    string Values = "") : IBoundedMessage
{
    /// <summary>Parts the values of the text codes in <see cref="Values"/>.</summary>
    public const char Separator = '\u001f';

    string? IBoundedMessage.Violation() => MessageLimits.Text(Values, 600);
}

/// <summary>An entity died.</summary>
[Message("rpg.entity_died")]
public readonly partial record struct EntityDied(uint Entity, uint? Killer, ulong Tick);

/// <summary>An entity respawned.</summary>
[Message("rpg.entity_respawned")]
public readonly partial record struct EntityRespawned(uint Entity, int X, int Y, ulong Tick);

/// <summary>Experience awarded.</summary>
[Message("rpg.experience_awarded")]
public readonly partial record struct ExperienceAwarded(uint Entity, long Amount, ulong Tick);

/// <summary>A new level.</summary>
[Message("rpg.level_up")]
public readonly partial record struct LevelUp(uint Entity, int NewLevel, ulong Tick);

/// <summary>A command was rejected.</summary>
[Message("rpg.command_rejected")]
public readonly partial record struct CommandRejected(uint Actor, uint Sequence, CommandRejectionReason Reason, ulong Tick);

/// <summary>An item was used.</summary>
[Message("rpg.item_used")]
public readonly partial record struct ItemUsed(uint Entity, int Slot, ulong Tick);

/// <summary>An item was equipped.</summary>
[Message("rpg.item_equipped")]
public readonly partial record struct ItemEquipped(uint Entity, EquipmentSlot Slot, ulong Tick);

/// <summary>An item was unequipped.</summary>
[Message("rpg.item_unequipped")]
public readonly partial record struct ItemUnequipped(uint Entity, EquipmentSlot Slot, ulong Tick);

/// <summary>An item was dropped.</summary>
[Message("rpg.item_dropped")]
public readonly partial record struct ItemDropped(uint Entity, uint GroundItem, ulong Tick);

/// <summary>An item was picked up.</summary>
[Message("rpg.item_picked_up")]
public readonly partial record struct ItemPickedUp(uint Entity, uint GroundItem, ulong Tick);

/// <summary>A purchase.</summary>
[Message("rpg.shop_purchase")]
public readonly partial record struct ShopPurchase(uint Entity, Guid Item, int Amount, int TotalPrice, ulong Tick);

/// <summary>A sale.</summary>
[Message("rpg.shop_sale")]
public readonly partial record struct ShopSale(uint Entity, Guid Item, int Amount, int TotalPrice, ulong Tick);

/// <summary>Party membership changed.</summary>
[Message("rpg.party_changed")]
public readonly partial record struct PartyChanged(Guid Entity, PartyChangeKind Kind, Guid Leader, ulong Tick);

/// <summary>One party member with the display state the party window renders.</summary>
public readonly record struct PartyMember(Guid Character, string Name, int Hp, int MaxHp);

/// <summary>The authoritative roster of one party, with member names and vitals.</summary>
[Message("rpg.party_roster")]
public readonly partial record struct PartyRoster(
    ulong Party,
    Guid Leader,
    ImmutableArray<PartyMember> Members,
    ulong Tick) : IBoundedMessage
{
    string? IBoundedMessage.Violation()
    {
        if (Members is { IsDefault: false, Length: > 8 })
        {
            return "A party roster has more than 8 members.";
        }

        if (!Members.IsDefault)
        {
            for (var index = 0; index < Members.Length; index++)
            {
                if (MessageLimits.Text(Members[index].Name, 64) is { } violation)
                {
                    return violation;
                }
            }
        }

        return null;
    }
}

/// <summary>The visible trade state changed for the receiving participant.</summary>
[Message("rpg.trade_updated")]
public readonly partial record struct TradeUpdated(
    ulong Trade,
    Guid Partner,
    TradeChangeKind Change,
    int Version,
    bool OwnConfirmed,
    bool PartnerConfirmed,
    ImmutableArray<TradeOfferSnapshot> OwnOffers,
    ImmutableArray<TradeOfferSnapshot> PartnerOffers,
    ulong Tick) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        OwnOffers is { IsDefault: false, Length: > 8 } || PartnerOffers is { IsDefault: false, Length: > 8 }
            ? "A trade side has more than 8 offers."
            : null;
}

/// <summary>A trade committed.</summary>
[Message("rpg.trade_committed")]
public readonly partial record struct TradeCommitted(uint A, uint B, ulong Tick);

/// <summary>A shop is open for the receiver.</summary>
[Message("rpg.shop_opened")]
public readonly partial record struct ShopOpened(uint Entity, Guid Shop, ulong Tick);

/// <summary>The shop closed.</summary>
[Message("rpg.shop_closed")]
public readonly partial record struct ShopClosed(uint Entity, ulong Tick);

/// <summary>An NPC says something to a player, with the dialogue node and offered choices.</summary>
[Message("rpg.dialogue_shown")]
public readonly partial record struct DialogueShown(
    uint Entity,
    Guid Speaker,
    Guid Dialogue,
    int Node,
    int Choices,
    ulong Tick);

/// <summary>The player's conversation ended.</summary>
[Message("rpg.dialogue_closed")]
public readonly partial record struct DialogueClosed(uint Entity, ulong Tick);

/// <summary>
/// Show a visual effect on a character, or at a place when the character is zero. The last number is the
/// character who caused it, or zero.
/// </summary>
[Message("rpg.visual_cue")]
public readonly partial record struct VisualCue(uint Entity, Guid Visual, int X, int Y, ulong Tick, uint From, bool OnBlow = false, bool Swing = false);
