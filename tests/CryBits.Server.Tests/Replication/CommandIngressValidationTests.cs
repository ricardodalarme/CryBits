using CryBits.Client.Modules;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Server.Replication;
using CryBits.Simulation.Buffers;

namespace CryBits.Server.Tests.Replication;

/// <summary>Every built-in command is refused at ingress when its values cannot be a client command.</summary>
public sealed class CommandIngressValidationTests
{
    private const CommandRejectionReason Range = CommandRejectionReason.OutOfRange;

    private static readonly GameModel Model = RpgServer.CreateDefaultGame();
    private static readonly ModuleCommandEncoder Encoder = new(Model);
    private static readonly ModuleCommandDecoder Decoder = new(Model);
    private static readonly EntityHandle Actor = new(3, 1);
    private static readonly EntityHandle Target = new(4, 1);
    private static readonly ContentId<ShopDefinition> Shop = new(Guid.Parse("018f0000-0000-7000-8000-000000000001"));
    private static readonly ContentId<ItemDefinition> Item = new(Guid.Parse("018f0000-0000-7000-8000-000000000002"));
    private static readonly ContentId<StatusDefinition> Status = new(
        Guid.Parse("018f0000-0000-7000-8000-000000000003")
    );

    private static Action<uint, EntityHandle> Send<T>(T command)
        where T : struct =>
        (sequence, actor) =>
        {
            Assert.True(Encoder.TryEncode(typeof(T), command, out var number, out var payload));
            Assert.True(Decoder.TryDecode(number, payload, actor, sequence, null, new CommandBuffer(), out _));
        };

    private static readonly Action<uint, EntityHandle>[] Valid =
    [
        Send(new Attack(Target)),
        Send(new UseItem(InventoryState.Capacity - 1)),
        Send(new MoveItem(0, 1, 1)),
        Send(new EquipItem(0)),
        Send(new UnequipItem(EquipmentSlot.Weapon, -1)),
        Send(new UnequipItem(EquipmentSlot.Weapon, EquipmentState.Capacity - 1)),
        Send(new DropItem(0, 1)),
        Send(new PickUpItem(Target)),
        Send(new UseHotbar(HotbarState.Capacity - 1)),
        Send(new BindHotbar(0, -1)),
        Send(new Interact(Target)),
        Send(new ChooseDialogue(0, -1)),
        Send(new UseEvent(0)),
        Send(new AnswerEvent(0, -1)),
        Send(new BuyItem(Shop, Item, 1)),
        Send(new SellItem(Shop, Item, 1)),
        Send(new SendChat(ChatChannel.Local, "hello", string.Empty)),
        Send(new InviteToParty(Target)),
        Send(new AcceptParty(Target)),
        Send(new LeaveParty()),
        Send(new InviteToTrade(Target)),
        Send(new OfferTrade(Target, 0, 1)),
        Send(new ConfirmTrade(Target, -1)),
        Send(new CancelTrade(Target)),
        Send(new AllocateStat(AttributeKind.Will, string.Empty)),
        Send(new AllocateStat(AttributeKind.Strength, "luck")),
        Send(new CancelStatus(Status)),
    ];

    [Fact]
    public void Good_values_are_accepted()
    {
        foreach (var send in Valid)
        {
            send(1, Actor);
        }
    }

    [Fact]
    public void A_zero_sequence_and_an_absent_actor_are_refused()
    {
        foreach (var send in Valid)
        {
            Refused(CommandRejectionReason.InvalidSequence, send, 0, Actor);
            Refused(Range, send, 1, EntityHandle.None);
        }
    }

    [Fact]
    public void Absent_targets_are_refused()
    {
        foreach (
            var send in new[]
            {
                Send(new PickUpItem(EntityHandle.None)),
                Send(new Interact(EntityHandle.None)),
                Send(new InviteToParty(EntityHandle.None)),
                Send(new AcceptParty(EntityHandle.None)),
                Send(new InviteToTrade(EntityHandle.None)),
                Send(new OfferTrade(EntityHandle.None, 0, 1)),
                Send(new ConfirmTrade(EntityHandle.None, 0)),
                Send(new CancelTrade(EntityHandle.None)),
            }
        )
        {
            Refused(Range, send);
        }
    }

    [Fact]
    public void Slots_outside_their_collection_are_refused()
    {
        foreach (var slot in new[] { -1, InventoryState.Capacity })
        {
            Refused(Range, Send(new UseItem(slot)));
            Refused(Range, Send(new EquipItem(slot)));
            Refused(Range, Send(new DropItem(slot, 1)));
            Refused(Range, Send(new OfferTrade(Target, slot, 1)));
            Refused(Range, Send(new MoveItem(slot, 0, 1)));
            Refused(Range, Send(new MoveItem(0, slot, 1)));
        }

        Refused(Range, Send(new BindHotbar(0, -2)));
        Refused(Range, Send(new BindHotbar(0, InventoryState.Capacity)));
        foreach (var slot in new[] { -1, HotbarState.Capacity })
        {
            Refused(Range, Send(new UseHotbar(slot)));
            Refused(Range, Send(new BindHotbar(slot, 0)));
        }

        Refused(Range, Send(new UnequipItem(EquipmentSlot.Weapon, -2)));
        Refused(Range, Send(new UnequipItem(EquipmentSlot.Weapon, EquipmentState.Capacity)));
    }

    [Fact]
    public void Amounts_that_are_not_positive_are_refused()
    {
        foreach (var amount in new[] { 0, -1 })
        {
            Refused(Range, Send(new DropItem(0, amount)));
            Refused(Range, Send(new MoveItem(0, 1, amount)));
            Refused(Range, Send(new OfferTrade(Target, 0, amount)));
            Refused(Range, Send(new BuyItem(Shop, Item, amount)));
            Refused(Range, Send(new SellItem(Shop, Item, amount)));
        }

        Refused(Range, Send(new ConfirmTrade(Target, -2)));
    }

    [Fact]
    public void Empty_identities_and_bad_stats_are_refused()
    {
        Refused(Range, Send(new BuyItem(ContentId<ShopDefinition>.Empty, Item, 1)));
        Refused(Range, Send(new BuyItem(Shop, ContentId<ItemDefinition>.Empty, 1)));
        Refused(Range, Send(new SellItem(ContentId<ShopDefinition>.Empty, Item, 1)));
        Refused(Range, Send(new SellItem(Shop, ContentId<ItemDefinition>.Empty, 1)));
        Refused(Range, Send(new CancelStatus(ContentId<StatusDefinition>.Empty)));
        Refused(CommandRejectionReason.InvalidState, Send(new AllocateStat(AttributeKind.Strength, "  ")));
        Refused(
            CommandRejectionReason.InvalidState,
            Send(new AllocateStat(AttributeKind.Strength, new string('a', 33)))
        );
    }

    [Fact]
    public void Bad_chat_is_refused()
    {
        Refused(CommandRejectionReason.Unauthorized, Send(new SendChat(ChatChannel.System, "hi", string.Empty)));
        Refused(CommandRejectionReason.InvalidMessage, Send(new SendChat(ChatChannel.Local, " \t\r\n", string.Empty)));
        Refused(
            CommandRejectionReason.InvalidMessage,
            Send(new SendChat(ChatChannel.Local, string.Empty, string.Empty))
        );
    }

    [Fact]
    public void Undefined_enum_values_do_not_decode()
    {
        foreach (
            var (type, command) in new (Type, object)[]
            {
                (typeof(UnequipItem), new UnequipItem((EquipmentSlot)200, -1)),
                (typeof(AllocateStat), new AllocateStat((AttributeKind)200, string.Empty)),
                (typeof(SendChat), new SendChat((ChatChannel)200, "hi", string.Empty)),
            }
        )
        {
            Assert.True(Encoder.TryEncode(type, command, out var number, out var payload));
            Assert.False(Decoder.TryDecode(number, payload, Actor, 1, null, new CommandBuffer(), out _));
        }
    }

    private static void Refused(
        CommandRejectionReason reason,
        Action<uint, EntityHandle> send,
        uint sequence = 1,
        EntityHandle? actor = null
    ) => Assert.Equal(reason, Assert.Throws<CommandValidationException>(() => send(sequence, actor ?? Actor)).Reason);
}
