using System.Reflection;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Gathering;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Social;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Gameplay.Shared.Tests.Events;

/// <summary>
/// Verifies that every event is a fact about one entity at one tick, and that no field is lost between
/// the producer and the consumer.
/// </summary>
public sealed class EventContractTests
{
    private static readonly Tick Tick = new(4321);
    private static readonly EntityHandle Entity = new(3, 1);
    private static readonly EntityHandle Other = new(4, 1);
    private static readonly EntityKey Key = new(Guid.Parse("018f0000-0000-7000-8000-000000000010"));
    private static readonly EntityKey OtherKey = new(Guid.Parse("018f0000-0000-7000-8000-00000000001a"));
    private static readonly MapId Map = new(Guid.Parse("018f0000-0000-7000-8000-000000000011"));
    private static readonly ContentId<ItemDefinition> Item = new(Guid.Parse("018f0000-0000-7000-8000-000000000012"));

    /// <summary>A move event carries the whole completed step.</summary>
    [Fact]
    public void Entity_moved_preserves_the_step_and_tick()
    {
        var fact = new EntityMovedEvent(
            Entity,
            new TilePosition(1, 2),
            new TilePosition(2, 2),
            new WorldPosition(64, 32),
            Direction.Right,
            Tick
        );

        Assert.Equal(Entity, fact.Entity);
        Assert.Equal(new TilePosition(1, 2), fact.From);
        Assert.Equal(new TilePosition(2, 2), fact.To);
        Assert.Equal(new WorldPosition(64, 32), fact.World);
        Assert.Equal(Direction.Right, fact.Facing);
        Assert.Equal(Tick, fact.Tick);
    }

    /// <summary>A warp event carries both maps, the destination tile, and the tick.</summary>
    [Fact]
    public void Entity_warped_preserves_the_maps_and_tick()
    {
        var destination = new MapId(Guid.Parse("018f0000-0000-7000-8000-000000000011"));
        var fact = new EntityWarpedEvent(Entity, Map, destination, new TilePosition(9, 9), Tick);

        Assert.Equal(Entity, fact.Entity);
        Assert.Equal(Map, fact.FromMap);
        Assert.Equal(destination, fact.ToMap);
        Assert.Equal(new TilePosition(9, 9), fact.Position);
        Assert.Equal(Tick, fact.Tick);
    }

    /// <summary>Damage keeps the attacker, the victim, the amount, and the critical flag apart.</summary>
    [Fact]
    public void Damage_dealt_preserves_combat_details()
    {
        var fact = new DamageDealtEvent(Entity, Other, 17, Critical: true, Tick);

        Assert.Equal(Entity, fact.Attacker);
        Assert.Equal(Other, fact.Victim);
        Assert.Equal(17, fact.Amount);
        Assert.True(fact.Critical);
        Assert.Equal(Tick, fact.Tick);
    }

    /// <summary>No killer is distinct from an explicit handle, because kill credit differs.</summary>
    [Fact]
    public void Entity_died_distinguishes_no_killer_from_a_handle()
    {
        var unattributed = new EntityDiedEvent(Entity, null, Tick);
        var attributed = new EntityDiedEvent(Entity, Other, Tick);
        var sentinel = new EntityDiedEvent(Entity, EntityHandle.None, Tick);

        Assert.Null(unattributed.Killer);
        Assert.Equal(Other, attributed.Killer);
        Assert.Equal(EntityHandle.None, sentinel.Killer);
        Assert.NotEqual(unattributed, attributed);
        Assert.NotEqual(attributed, sentinel);
    }

    /// <summary>A respawn event carries the tile the entity reappears on.</summary>
    [Fact]
    public void Entity_respawned_preserves_the_position()
    {
        var fact = new EntityRespawnedEvent(Entity, new TilePosition(4, 5), Tick);

        Assert.Equal(Entity, fact.Entity);
        Assert.Equal(new TilePosition(4, 5), fact.Position);
        Assert.Equal(Tick, fact.Tick);
    }

    /// <summary>ProgressionState events carry the awarded amount and the new level.</summary>
    [Fact]
    public void Progression_events_preserve_their_payload()
    {
        var experience = new ExperienceAwardedEvent(Entity, 12_345_678_901L, Tick);
        var level = new LevelUpEvent(Entity, 42, Tick);

        Assert.Equal(Entity, experience.Entity);
        Assert.Equal(12_345_678_901L, experience.Amount);
        Assert.Equal(Tick, experience.Tick);

        Assert.Equal(Entity, level.Entity);
        Assert.Equal(42, level.NewLevel);
        Assert.Equal(Tick, level.Tick);
    }

    /// <summary>A rejection echoes the client sequence and the structured reason.</summary>
    [Fact]
    public void Command_rejected_preserves_the_sequence_and_reason()
    {
        var fact = new CommandRejectedEvent(Entity, 99, CommandRejectionReason.OutOfRangeTarget, Tick);

        Assert.Equal(Entity, fact.Actor);
        Assert.Equal(99u, fact.Sequence);
        Assert.Equal(CommandRejectionReason.OutOfRangeTarget, fact.Reason);
        Assert.Equal(Tick, fact.Tick);
    }

    /// <summary>
    /// A command that never carried a usable sequence is still rejectable: the zero sequence is legal on
    /// the rejection fact even though no client command may carry it.
    /// </summary>
    [Fact]
    public void Command_rejected_allows_the_zero_sequence()
    {
        var fact = new CommandRejectedEvent(Entity, 0, CommandRejectionReason.InvalidSequence, Tick);

        Assert.Equal(0u, fact.Sequence);
        Assert.Equal(CommandRejectionReason.InvalidSequence, fact.Reason);
    }

    /// <summary>A chat event carries the bounded text exactly as the server accepted it.</summary>
    [Fact]
    public void Chat_message_preserves_the_text()
    {
        var message = FixedString256.From("well met");
        var fact = new ChatMessageEvent(Entity, ChatChannel.Party, message, Tick);

        Assert.Equal(Entity, fact.Sender);
        Assert.Equal(ChatChannel.Party, fact.Channel);
        Assert.Equal(message, fact.Message);
        Assert.Equal(Tick, fact.Tick);
    }

    /// <summary>Item events keep the inventory slot, equipment slot, and ground item distinct.</summary>
    [Fact]
    public void Item_events_preserve_their_target()
    {
        var used = new ItemUsedEvent(Entity, 7, Tick);
        var equipped = new ItemEquippedEvent(Entity, EquipmentSlot.Shield, Tick);
        var unequipped = new ItemUnequippedEvent(Entity, EquipmentSlot.Boots, Tick);
        var pickedUp = new ItemPickedUpEvent(Entity, Other, Tick);
        var dropped = new ItemDroppedEvent(Entity, Other, Tick);

        Assert.Equal(7, used.Slot);
        Assert.Equal(EquipmentSlot.Shield, equipped.Slot);
        Assert.Equal(EquipmentSlot.Boots, unequipped.Slot);
        Assert.Equal(Other, pickedUp.GroundItem);
        Assert.Equal(Other, dropped.GroundItem);
        Assert.Equal(Tick, used.Tick);
        Assert.Equal(Tick, equipped.Tick);
        Assert.Equal(Tick, unequipped.Tick);
        Assert.Equal(Tick, pickedUp.Tick);
        Assert.Equal(Tick, dropped.Tick);
    }

    /// <summary>Shop events carry the item, the quantity, and the total the server charged or paid.</summary>
    [Fact]
    public void Shop_events_preserve_the_totals()
    {
        var purchase = new ShopPurchaseEvent(Entity, Item, 3, 150, Tick);
        var sale = new ShopSaleEvent(Entity, Item, 2, 60, Tick);

        Assert.Equal(Item, purchase.Item);
        Assert.Equal(3, purchase.Amount);
        Assert.Equal(150, purchase.TotalPrice);
        Assert.Equal(Item, sale.Item);
        Assert.Equal(2, sale.Amount);
        Assert.Equal(60, sale.TotalPrice);
        Assert.Equal(Tick, purchase.Tick);
        Assert.Equal(Tick, sale.Tick);
    }

    /// <summary>Social events carry the membership change and both trade participants.</summary>
    [Fact]
    public void Social_events_preserve_the_participants()
    {
        var party = new PartyChangedEvent(Key, PartyChangeKind.LeaderChanged, Key, Tick);
        var trade = new TradeCommittedEvent(Entity, Other, Key, OtherKey, Tick);

        Assert.Equal(Key, party.Entity);
        Assert.Equal(PartyChangeKind.LeaderChanged, party.Kind);
        Assert.Equal(Key, party.Leader);
        Assert.Equal(Entity, trade.A);
        Assert.Equal(Other, trade.B);
        Assert.Equal(Key, trade.ParticipantA);
        Assert.Equal(OtherKey, trade.ParticipantB);
        Assert.Equal(Tick, party.Tick);
        Assert.Equal(Tick, trade.Tick);
    }

    /// <summary>No event type may drop the tick it occurred at.</summary>
    [Fact]
    public void Every_event_preserves_its_tick()
    {
        var events = EveryEvent();

        foreach (var fact in events)
        {
            var tick = (Tick)fact.GetType().GetProperty(nameof(EntityMovedEvent.Tick))!.GetValue(fact)!;
            Assert.Equal(Tick, tick);
        }
    }

    /// <summary>The tick sample must cover every event contract.</summary>
    [Fact]
    public void Every_event_type_is_covered_by_the_tick_sample()
    {
        var reflected = new[] { typeof(EntityMovedEvent).Assembly, typeof(RpgShared).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type =>
                type.IsPublic
                && type.Name.EndsWith("Event", StringComparison.Ordinal)
                && type.Namespace != "CryBits.Gameplay.Shared.Spells"
                && type.IsValueType
                && !type.IsEnum
                && type.GetCustomAttribute<CommandAttribute>() is null
            )
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal);

        var covered = EveryEvent().Select(fact => fact.GetType().Name).OrderBy(name => name, StringComparer.Ordinal);

        Assert.Equal(reflected, covered);
    }

    /// <summary>The enum values that travel with the events stay stable and complete.</summary>
    [Fact]
    public void Event_enums_are_stable()
    {
        Assert.Equal(0, (int)EntityKind.Player);
        Assert.Equal(3, (int)EntityKind.Effect);
        Assert.Equal(4, (int)EntityKind.Area);
        Assert.Equal(0, (int)PartyChangeKind.Invited);
        Assert.Equal(5, (int)PartyChangeKind.Disbanded);
        Assert.Equal(6, (int)PartyChangeKind.Declined);
        Assert.Equal(5, Enum.GetValues<EntityKind>().Length);
        Assert.Equal(7, Enum.GetValues<PartyChangeKind>().Length);
        Assert.Equal(6, Enum.GetValues<TradeChangeKind>().Length);
    }

    private static PartyRosterEvent CreatePartyRoster()
    {
        var members = default(PartyMemberList);
        members[0] = new PartyMemberState(Key, FixedString64.From("Hero"), 100, 100);
        return new PartyRosterEvent(7, Key, members, 1, Tick);
    }

    private static TradeUpdatedEvent CreateTradeUpdate()
    {
        var offers = default(TradeOfferList);
        offers[0] = new TradeOfferSnapshot(0, Guid.Parse("018f0000-0000-7000-8000-000000000012"), 1);
        return new TradeUpdatedEvent(
            9,
            Key,
            Key,
            TradeChangeKind.OfferChanged,
            1,
            false,
            false,
            offers,
            default,
            1,
            0,
            Tick
        );
    }

    private static object[] EveryEvent() =>
        [
            new EntityMovedEvent(
                Entity,
                TilePosition.Zero,
                new TilePosition(0, 1),
                WorldPosition.Zero,
                Direction.Down,
                Tick
            ),
            new EntityWarpedEvent(Entity, Map, Map, new TilePosition(1, 1), Tick),
            new DamageDealtEvent(Entity, Other, 1, Critical: false, Tick),
            new SwungEvent(Entity, Tick),
            new SummonSpawnedEvent(Entity, Other, default, 600, Map, WorldPosition.Zero, Tick),
            new SummonEndedEvent(Entity, Other, default, SummonEndReason.Expired, Tick),
            new EntityDiedEvent(Entity, Other, Tick),
            new EntityRespawnedEvent(Entity, TilePosition.Zero, Tick),
            new ExperienceAwardedEvent(Entity, 1, Tick),
            new LevelUpEvent(Entity, 2, Tick),
            new CommandRejectedEvent(Entity, 3, CommandRejectionReason.InvalidState, Tick),
            new ChatMessageEvent(Entity, ChatChannel.Local, FixedString256.From("hi"), Tick),
            new ItemUsedEvent(Entity, 0, Tick),
            new ItemEquippedEvent(Entity, EquipmentSlot.Weapon, Tick),
            new ItemUnequippedEvent(Entity, EquipmentSlot.Weapon, Tick),
            new ItemPickedUpEvent(Entity, Other, Tick),
            new ItemDroppedEvent(Entity, Other, Tick),
            new ShopOpenedEvent(Entity, default, Tick),
            new ShopClosedEvent(Entity, Tick),
            new BankShownEvent(Entity, default, BankPlace.Personal, true, 1, 0, 0, 1, default, 0, Tick),
            new BankClosedEvent(Entity, Tick),
            new CraftFailedEvent(Entity, default, Tick),
            new RecipeCheckedEvent(Entity, default, true, Tick),
            new RecipeLearnedEvent(Entity, default, Tick),
            new GatheredEvent(Entity, default, default, 1, Tick),
            new ProfessionLevelEvent(Entity, default, 2, Tick),
            new CraftingOpenedEvent(Entity, default, Tick),
            new CraftingClosedEvent(Entity, Tick),
            new ItemCraftedEvent(Entity, default, Tick),
            new PlayerInspectedEvent(
                Entity,
                FixedString64.From("Hero"),
                default,
                default,
                1,
                true,
                default,
                default,
                Tick
            ),
            new DialogueShownEvent(Entity, default, default, 0, 0, Tick),
            new DialogueClosedEvent(Entity, Tick),
            new EventCueEvent(Entity, default, 0, 0, Tick),
            new VisualCueEvent(Entity, default, default, default, Tick),
            new ShopPurchaseEvent(Entity, Item, 1, 10, Tick),
            new ShopSaleEvent(Entity, Item, 1, 5, Tick),
            new PartyChangedEvent(Key, PartyChangeKind.Joined, Key, Tick),
            CreatePartyRoster(),
            new TradeCommittedEvent(Entity, Other, Key, OtherKey, Tick),
            CreateTradeUpdate(),
            new EffectAppliedEvent(Entity, Other, FixedString64.From("heal"), 5, 0, Tick),
            new StatusChangedEvent(
                Entity,
                Other,
                new ContentId<StatusDefinition>(Guid.Parse("018f0000-0000-7000-8000-000000000003")),
                StatusChangeKind.Applied,
                1,
                Tick
            ),
            new AreaSpawnedEvent(Entity, Other, default, Map, default, Direction.Down, 0, Tick),
            new AreaEffectEvent(Entity, Other, Other, default, AreaEffectPhase.Entered, Tick),
        ];
}
