using CryBits.Contracts.Events;
using CryBits.Contracts.Components;
using CryBits.Contracts.Commands;
using CryBits.Content.Definitions;
using System.Buffers;
using System.Collections.Immutable;
using CryBits.Contracts;
using CryBits.Networking.Commands;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Tests.Gameplay;

/// <summary>Factories and payload helpers shared by the gameplay wire tests.</summary>
internal static class GameplayTestData
{
    internal const uint Actor = 7;
    internal const uint OtherActor = 8;
    internal const uint Target = 21;
    internal static readonly Guid Shop = new("11111111-2222-3333-4444-555555555555");
    internal static readonly Guid Item = new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    internal static readonly Guid Map = new("01234567-89ab-cdef-0123-456789abcdef");

    /// <summary>Every command message with its declared id, in schema order.</summary>
    internal static (GameplayCommandKind Kind, ushort Id, object Message)[] CommandMessages()
    {
        return
        [
            (GameplayCommandKind.Move, MessageIds.Move, new Move(Actor, 1, (byte)1, MovementMode.Run)),
            (GameplayCommandKind.Attack, MessageIds.Attack, new Attack(Actor, 2, Target)),
            (GameplayCommandKind.UseItem, MessageIds.UseItem, new UseItem(Actor, 3, 4)),
            (GameplayCommandKind.UseHotbar, MessageIds.UseHotbar, new UseHotbar(Actor, 4, 5)),
            (GameplayCommandKind.Equip, MessageIds.Equip, new Equip(Actor, 5, 6)),
            (GameplayCommandKind.Unequip, MessageIds.Unequip, new Unequip(Actor, 6, EquipmentSlot.Armor)),
            (GameplayCommandKind.DropItem, MessageIds.DropItem, new DropItem(Actor, 7, 8, 2)),
            (GameplayCommandKind.PickupItem, MessageIds.PickupItem, new PickupItem(Actor, 8, Target)),
            (GameplayCommandKind.ShopBuy, MessageIds.ShopBuy, new ShopBuy(Actor, 9, Shop, Item, 2)),
            (GameplayCommandKind.ShopSell, MessageIds.ShopSell, new ShopSell(Actor, 10, Shop, Item, 3)),
            (GameplayCommandKind.Chat, MessageIds.Chat, new Chat(Actor, 11, ChatChannel.Global, "hello", "target")),
            (GameplayCommandKind.Warp, MessageIds.Warp, new Warp(Actor, 12, Map, 10, 20)),
            (GameplayCommandKind.PartyInvite, MessageIds.PartyInvite, new PartyInvite(Actor, 13, Target)),
            (GameplayCommandKind.PartyAccept, MessageIds.PartyAccept, new PartyAccept(Actor, 14, Target)),
            (GameplayCommandKind.PartyLeave, MessageIds.PartyLeave, new PartyLeave(Actor, 15)),
            (GameplayCommandKind.TradeInvite, MessageIds.TradeInvite, new TradeInvite(Actor, 16, Target)),
            (GameplayCommandKind.TradeOffer, MessageIds.TradeOffer, new TradeOffer(Actor, 17, Target, 9, 4)),
            (GameplayCommandKind.TradeConfirm, MessageIds.TradeConfirm, new TradeConfirm(Actor, 18, Target)),
            (GameplayCommandKind.TradeCancel, MessageIds.TradeCancel, new TradeCancel(Actor, 19, Target)),
            (GameplayCommandKind.AllocateStat, MessageIds.AllocateStat, new AllocateStat(Actor, 20, AttributeKind.Will)),
            (GameplayCommandKind.Interact, MessageIds.Interact, new Interact(Actor, 21, Actor + 1)),
            (GameplayCommandKind.MoveItem, MessageIds.MoveItem, new MoveItem(Actor, 22, 0, 1, 2)),
            (GameplayCommandKind.BindHotbar, MessageIds.BindHotbar, new BindHotbar(Actor, 23, 0, -1)),
            (GameplayCommandKind.DialogueChoose, MessageIds.DialogueChoose, new DialogueChoose(Actor, 24, 1, -1)),
        ];
    }

    /// <summary>Every event message with its declared id, in schema order.</summary>
    internal static (GameplayEventKind Kind, ushort Id, object Message)[] EventMessages()
    {
        return
        [
            (GameplayEventKind.ChatMessage, MessageIds.ChatMessage, new ChatMessage(Actor, ChatChannel.Local, "hello", 100)),
            (GameplayEventKind.DamageDealt, MessageIds.DamageDealt, new DamageDealt(1, 2, 10, true, 100)),
            (GameplayEventKind.EntityDied, MessageIds.EntityDied, new EntityDied(1, 2, 100)),
            (GameplayEventKind.EntityRespawned, MessageIds.EntityRespawned, new EntityRespawned(1, 5, 6, 100)),
            (GameplayEventKind.ExperienceAwarded, MessageIds.ExperienceAwarded, new ExperienceAwarded(1, 50, 100)),
            (GameplayEventKind.LevelUp, MessageIds.LevelUp, new LevelUp(1, 5, 100)),
            (GameplayEventKind.CommandRejected, MessageIds.CommandRejected, new CommandRejected(1, 7, CommandRejectionReason.OnCooldown, 100)),
            (GameplayEventKind.ItemUsed, MessageIds.ItemUsed, new ItemUsed(1, 2, 100)),
            (GameplayEventKind.ItemEquipped, MessageIds.ItemEquipped, new ItemEquipped(1, EquipmentSlot.Weapon, 100)),
            (GameplayEventKind.ItemUnequipped, MessageIds.ItemUnequipped, new ItemUnequipped(1, EquipmentSlot.Shield, 100)),
            (GameplayEventKind.ItemDropped, MessageIds.ItemDropped, new ItemDropped(1, 9, 100)),
            (GameplayEventKind.ItemPickedUp, MessageIds.ItemPickedUp, new ItemPickedUp(1, 9, 100)),
            (GameplayEventKind.ShopPurchase, MessageIds.ShopPurchase, new ShopPurchase(1, Item, 2, 50, 100)),
            (GameplayEventKind.ShopSale, MessageIds.ShopSale, new ShopSale(1, Item, 3, 40, 100)),
            (GameplayEventKind.PartyChanged, MessageIds.PartyChanged, new PartyChanged(
                Guid.Parse("11111111-1111-4111-8111-111111111111"),
                PartyChangeKind.Joined,
                Guid.Parse("22222222-2222-4222-8222-222222222222"),
                100)),
            (GameplayEventKind.TradeCommitted, MessageIds.TradeCommitted, new TradeCommitted(1, 2, 100)),
            (GameplayEventKind.ShopOpened, MessageIds.ShopOpened, new ShopOpened(1, Shop, 100)),
            (GameplayEventKind.ShopClosed, MessageIds.ShopClosed, new ShopClosed(1, 100)),
            (GameplayEventKind.DialogueShown, MessageIds.DialogueShown, new DialogueShown(1, Shop, Item, 2, 5, 100)),
            (GameplayEventKind.DialogueClosed, MessageIds.DialogueClosed, new DialogueClosed(1, 100)),
            (GameplayEventKind.PartyRoster, MessageIds.PartyRoster, new PartyRoster(
                7,
                Guid.Parse("22222222-2222-4222-8222-222222222222"),
                [new PartyMember(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Alice", 90, 100)],
                100)),
            (GameplayEventKind.TradeUpdated, MessageIds.TradeUpdated, new TradeUpdated(
                9,
                Guid.Parse("22222222-2222-4222-8222-222222222222"),
                TradeChangeKind.OfferChanged,
                3,
                true,
                false,
                [new TradeOfferSnapshot(0, Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"), 2)],
                [],
                100)),
        ];
    }

    internal static byte[] Encode(ushort messageId, object message)
    {
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(messageId, message, writer));
        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] Encode(Action<IBufferWriter<byte>> write)
    {
        var writer = new ArrayBufferWriter<byte>();
        write(writer);
        return writer.WrittenSpan.ToArray();
    }

    internal static T Decode<T>(ushort messageId, byte[] payload)
        where T : struct
    {
        Assert.True(MessageRegistry.TryRead(messageId, payload, out object? message, out var error));
        Assert.False(error.IsError);
        return Assert.IsType<T>(message);
    }

    internal static void AssertPayloadEqual(object expected, object actual)
    {
        Assert.Equal(expected.GetType(), actual.GetType());

        foreach (var property in expected.GetType().GetProperties())
        {
            object? left = property.GetValue(expected);
            object? right = property.GetValue(actual);

            if (left is ReadOnlyMemory<byte> leftBytes)
            {
                Assert.Equal(leftBytes.ToArray(), ((ReadOnlyMemory<byte>)right!).ToArray());
            }
            else
            {
                Assert.Equal(left, right);
            }
        }
    }
}
