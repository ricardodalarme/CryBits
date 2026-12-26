using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Tests.Commands;

/// <summary>
/// Verifies the invariants every client command shares: a non-zero sequence, a real actor, and
/// command-specific range checks. Every guard reports a structured
/// <see cref="CommandRejectionReason"/> so ingress can turn the failure into a rejection event.
/// </summary>
public sealed class CommandValidationTests
{
    private static readonly EntityHandle Actor = new(3, 1);
    private static readonly EntityHandle Target = new(4, 1);
    private static readonly EntityHandle GroundItem = new(5, 1);
    private static readonly ContentId<ShopDefinition> Shop = new(Guid.Parse("018f0000-0000-7000-8000-000000000001"));
    private static readonly ContentId<ItemDefinition> Item = new(Guid.Parse("018f0000-0000-7000-8000-000000000002"));
    private static readonly FixedString256 Message = FixedString256.From("hello");
    private static readonly FixedString64 TargetName = FixedString64.From("alice");

    private static readonly CommandFactory[] Factories =
    [
        new(nameof(MoveCommand), (actor, sequence) => new MoveCommand(actor, sequence, (byte)17, MovementMode.Run)),
        new(nameof(AttackCommand), (actor, sequence) => new AttackCommand(actor, sequence, Target)),
        new(nameof(UseItemCommand), (actor, sequence) => new UseItemCommand(actor, sequence, 0)),
        new(nameof(UseHotbarCommand), (actor, sequence) => new UseHotbarCommand(actor, sequence, 0)),
        new(nameof(EquipCommand), (actor, sequence) => new EquipCommand(actor, sequence, 0)),
        new(nameof(UnequipCommand), (actor, sequence) => new UnequipCommand(actor, sequence, EquipmentSlot.Weapon)),
        new(nameof(DropItemCommand), (actor, sequence) => new DropItemCommand(actor, sequence, 0, 1)),
        new(nameof(PickupItemCommand), (actor, sequence) => new PickupItemCommand(actor, sequence, GroundItem)),
        new(nameof(MoveItemCommand), (actor, sequence) => new MoveItemCommand(actor, sequence, 0, 1, 1)),
        new(nameof(BindHotbarCommand), (actor, sequence) => new BindHotbarCommand(actor, sequence, 0, BindHotbarCommand.Clear)),
        new(nameof(InteractCommand), (actor, sequence) => new InteractCommand(actor, sequence, GroundItem)),
        new(nameof(DialogueChooseCommand), (actor, sequence) => new DialogueChooseCommand(actor, sequence, 0, 0)),
        new(nameof(EventInteractCommand), (actor, sequence) => new EventInteractCommand(actor, sequence, 0)),
        new(nameof(EventAnswerCommand), (actor, sequence) => new EventAnswerCommand(actor, sequence, 0, EventAnswerCommand.Continue)),
        new(nameof(ShopBuyCommand), (actor, sequence) => new ShopBuyCommand(actor, sequence, Shop, Item, 1)),
        new(nameof(ShopSellCommand), (actor, sequence) => new ShopSellCommand(actor, sequence, Shop, Item, 1)),
        new(nameof(ChatCommand), (actor, sequence) => new ChatCommand(actor, sequence, ChatChannel.Local, Message, TargetName)),
        new(nameof(PartyInviteCommand), (actor, sequence) => new PartyInviteCommand(actor, sequence, Target)),
        new(nameof(PartyAcceptCommand), (actor, sequence) => new PartyAcceptCommand(actor, sequence, Target)),
        new(nameof(PartyLeaveCommand), (actor, sequence) => new PartyLeaveCommand(actor, sequence)),
        new(nameof(TradeInviteCommand), (actor, sequence) => new TradeInviteCommand(actor, sequence, Target)),
        new(nameof(TradeOfferCommand), (actor, sequence) => new TradeOfferCommand(actor, sequence, Target, 0, 1)),
        new(nameof(TradeConfirmCommand), (actor, sequence) => new TradeConfirmCommand(actor, sequence, Target)),
        new(nameof(TradeCancelCommand), (actor, sequence) => new TradeCancelCommand(actor, sequence, Target)),
        new(nameof(AllocateStatCommand), (actor, sequence) => new AllocateStatCommand(actor, sequence, AttributeKind.Will)),
        new(nameof(CancelStatusCommand), (actor, sequence) => new CancelStatusCommand(actor, sequence, new ContentId<StatusDefinition>(Guid.Parse("018f0000-0000-7000-8000-000000000003")))),
    ];

    /// <summary>Every command must reject the sequence zero reserved for system commands.</summary>
    [Fact]
    public void Every_command_rejects_sequence_zero()
    {
        foreach (var factory in Factories)
        {
            var exception = Assert.Throws<CommandValidationException>(() => factory.Create(Actor, 0));

            Assert.Equal(CommandRejectionReason.InvalidSequence, exception.Reason);
            Assert.False(string.IsNullOrWhiteSpace(exception.Message));
        }
    }

    /// <summary>Every command must carry the actor and the client sequence unchanged.</summary>
    [Fact]
    public void Every_command_preserves_actor_and_sequence()
    {
        const uint sequence = 42;

        foreach (var factory in Factories)
        {
            var command = factory.Create(Actor, sequence);
            var type = command.GetType();

            Assert.Equal(Actor, (EntityHandle)type.GetProperty(nameof(MoveCommand.Actor))!.GetValue(command)!);
            Assert.Equal(sequence, (uint)type.GetProperty(nameof(MoveCommand.Sequence))!.GetValue(command)!);
        }
    }

    /// <summary>Every command must reject the explicit absent-entity sentinel as its actor.</summary>
    [Fact]
    public void Every_command_rejects_the_none_actor()
    {
        foreach (var factory in Factories)
        {
            var exception = Assert.Throws<CommandValidationException>(() => factory.Create(EntityHandle.None, 1));

            Assert.Equal(CommandRejectionReason.OutOfRange, exception.Reason);
        }
    }

    /// <summary>The factory list must not silently fall behind the command contracts.</summary>
    [Fact]
    public void Every_command_type_is_covered_by_the_factories()
    {
        var reflected = new[] { typeof(MoveCommand).Assembly, typeof(RpgShared).Assembly }.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsPublic && type.Name.EndsWith("Command", StringComparison.Ordinal) && type.IsValueType && !type.IsEnum)
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal);

        var covered = Factories
            .Select(factory => factory.Name)
            .OrderBy(name => name, StringComparer.Ordinal);

        Assert.Equal(reflected, covered);
    }

    /// <summary>An undefined movement mode is a programming error, not a mode.</summary>
    [Fact]
    public void Move_command_requires_a_defined_movement_mode()
    {
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(
                () => new MoveCommand(Actor, 1, (byte)49, (MovementMode)2)).Reason);
    }

    /// <summary>Inventory slot commands reject both the negative and the one-past-the-end slot.</summary>
    [Fact]
    public void Inventory_slot_commands_reject_out_of_range_slots()
    {
        foreach (var slot in new[] { -1, InventoryState.Capacity })
        {
            Assert.Equal(
                CommandRejectionReason.OutOfRange,
                Assert.Throws<CommandValidationException>(() => new UseItemCommand(Actor, 1, slot)).Reason);
            Assert.Equal(
                CommandRejectionReason.OutOfRange,
                Assert.Throws<CommandValidationException>(() => new EquipCommand(Actor, 1, slot)).Reason);
            Assert.Equal(
                CommandRejectionReason.OutOfRange,
                Assert.Throws<CommandValidationException>(() => new DropItemCommand(Actor, 1, slot, 1)).Reason);
            Assert.Equal(
                CommandRejectionReason.OutOfRange,
                Assert.Throws<CommandValidationException>(() => new TradeOfferCommand(Actor, 1, Target, slot, 1)).Reason);
        }
    }

    /// <summary>Hotbar commands reject both the negative and the one-past-the-end binding.</summary>
    [Fact]
    public void Hotbar_commands_reject_out_of_range_slots()
    {
        foreach (var slot in new[] { -1, HotbarState.Capacity })
        {
            Assert.Equal(
                CommandRejectionReason.OutOfRange,
                Assert.Throws<CommandValidationException>(() => new UseHotbarCommand(Actor, 1, slot)).Reason);
        }
    }

    /// <summary>The last slot of each collection is legal.</summary>
    [Fact]
    public void Slot_commands_accept_the_last_valid_slot()
    {
        Assert.Equal(
            InventoryState.Capacity - 1,
            new UseItemCommand(Actor, 1, InventoryState.Capacity - 1).InventorySlot);
        Assert.Equal(
            InventoryState.Capacity - 1,
            new EquipCommand(Actor, 1, InventoryState.Capacity - 1).InventorySlot);
        Assert.Equal(
            HotbarState.Capacity - 1,
            new UseHotbarCommand(Actor, 1, HotbarState.Capacity - 1).HotbarSlot);
    }

    /// <summary>An equipment slot must be one of the defined slots.</summary>
    [Fact]
    public void Unequip_rejects_an_undefined_equipment_slot()
    {
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(
                () => new UnequipCommand(Actor, 1, (EquipmentSlot)6)).Reason);
    }

    /// <summary>Amounts are quantities, so zero and negative values are rejected.</summary>
    /// <param name="amount">The invalid amount.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Amount_commands_reject_non_positive_amounts(int amount)
    {
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new DropItemCommand(Actor, 1, 0, amount)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new ShopBuyCommand(Actor, 1, Shop, Item, amount)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new ShopSellCommand(Actor, 1, Shop, Item, amount)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new TradeOfferCommand(Actor, 1, Target, 0, amount)).Reason);
    }

    /// <summary>Target-bearing commands reject the explicit absent-entity sentinel.</summary>
    [Fact]
    public void Target_commands_reject_the_none_handle()
    {
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new PickupItemCommand(Actor, 1, EntityHandle.None)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new PartyInviteCommand(Actor, 1, EntityHandle.None)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new PartyAcceptCommand(Actor, 1, EntityHandle.None)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new TradeInviteCommand(Actor, 1, EntityHandle.None)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new TradeOfferCommand(Actor, 1, EntityHandle.None, 0, 1)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new TradeConfirmCommand(Actor, 1, EntityHandle.None)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(() => new TradeCancelCommand(Actor, 1, EntityHandle.None)).Reason);
    }

    /// <summary>A trade confirm accepts the current-version sentinel or a non-negative offer version.</summary>
    [Fact]
    public void Trade_confirm_rejects_an_unknown_negative_offer_version()
    {
        var latest = new TradeConfirmCommand(Actor, 1, Target, 0);
        Assert.Equal(0, latest.OfferVersion);

        var current = new TradeConfirmCommand(Actor, 2, Target);
        Assert.Equal(TradeConfirmCommand.CurrentOfferVersion, current.OfferVersion);

        var rejection = Assert.Throws<CommandValidationException>(
            () => new TradeConfirmCommand(Actor, 3, Target, -2));
        Assert.Equal(CommandRejectionReason.OutOfRange, rejection.Reason);
    }

    /// <summary>Shop commands need both content identities.</summary>
    [Fact]
    public void Shop_commands_reject_empty_content_identities()
    {
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(
                () => new ShopBuyCommand(Actor, 1, ContentId<ShopDefinition>.Empty, Item, 1)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(
                () => new ShopBuyCommand(Actor, 1, Shop, ContentId<ItemDefinition>.Empty, 1)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(
                () => new ShopSellCommand(Actor, 1, ContentId<ShopDefinition>.Empty, Item, 1)).Reason);
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(
                () => new ShopSellCommand(Actor, 1, Shop, ContentId<ItemDefinition>.Empty, 1)).Reason);
    }

    /// <summary>A chat command needs a defined channel and a message with visible text.</summary>
    [Fact]
    public void Chat_rejects_an_undefined_channel_and_empty_text()
    {
        Assert.Equal(
            CommandRejectionReason.OutOfRange,
            Assert.Throws<CommandValidationException>(
                () => new ChatCommand(Actor, 1, (ChatChannel)6, Message, TargetName)).Reason);

        Assert.Equal(
            CommandRejectionReason.InvalidMessage,
            Assert.Throws<CommandValidationException>(
                () => new ChatCommand(Actor, 1, ChatChannel.Local, default, TargetName)).Reason);
    }

    /// <summary>Whitespace-only text is as unusable as an empty body and reports the same reason.</summary>
    /// <param name="text">The unusable body.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\r\n")]
    [InlineData(" \t\r\n")]
    public void Chat_rejects_whitespace_only_text(string text)
    {
        Assert.Equal(
            CommandRejectionReason.InvalidMessage,
            Assert.Throws<CommandValidationException>(
                () => new ChatCommand(Actor, 1, ChatChannel.Local, FixedString256.From(text), TargetName)).Reason);
    }

    /// <summary>Text with a visible character is accepted even when it is padded with whitespace.</summary>
    [Fact]
    public void Chat_accepts_text_with_a_visible_character()
    {
        var command = new ChatCommand(Actor, 1, ChatChannel.Local, FixedString256.From("  ok  "), TargetName);

        Assert.Equal(FixedString256.From("  ok  "), command.Message);
    }

    /// <summary>The validated payload of each command survives construction.</summary>
    [Fact]
    public void Commands_preserve_their_payload()
    {
        var chat = new ChatCommand(Actor, 8, ChatChannel.Private, Message, TargetName);
        Assert.Equal(ChatChannel.Private, chat.Channel);
        Assert.Equal(Message, chat.Message);
        Assert.Equal(TargetName, chat.TargetName);

        var buy = new ShopBuyCommand(Actor, 9, Shop, Item, 3);
        Assert.Equal(Shop, buy.Shop);
        Assert.Equal(Item, buy.Item);
        Assert.Equal(3, buy.Amount);

        var drop = new DropItemCommand(Actor, 10, 4, 2);
        Assert.Equal(4, drop.InventorySlot);
        Assert.Equal(2, drop.Amount);

        var offer = new TradeOfferCommand(Actor, 11, Target, 5, 6);
        Assert.Equal(Target, offer.Target);
        Assert.Equal(5, offer.InventorySlot);
        Assert.Equal(6, offer.Amount);
    }

    private readonly record struct CommandFactory(string Name, Func<EntityHandle, uint, object> Create);
}
