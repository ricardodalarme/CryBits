using CryBits.Protocol.Commands;
using CryBits.Protocol.Messages;
using CryBits.Protocol.Snapshots;

namespace CryBits.Protocol.Tests.Gameplay;

/// <summary>
/// Locks the gameplay schema surface: append-only ids, contiguous ranges, and the
/// channel table the framing layer relies on.
/// </summary>
public sealed class GameplaySchemaTests
{
    [Fact]
    public void CommandIds_AreContiguousFrom11To29()
    {
        Assert.Equal(11, GameplayCommandIds.First);
        Assert.Equal(29, GameplayCommandIds.Last);
        Assert.Equal(19, Enum.GetValues<GameplayCommandKind>().Length);

        int expected = GameplayCommandIds.First;
        foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
        {
            Assert.Equal(expected, GameplayCommandIds.MessageId(kind));
            Assert.True(GameplayCommandIds.TryGetKind((ushort)expected, out GameplayCommandKind actual));
            Assert.Equal(kind, actual);
            expected++;
        }

        Assert.Equal(GameplayCommandIds.Last + 1, expected);
    }

    [Fact]
    public void EventIds_AreContiguousFrom30To45()
    {
        Assert.Equal(30, GameplayEventIds.First);
        Assert.Equal(45, GameplayEventIds.Last);
        Assert.Equal(16, Enum.GetValues<GameplayEventKind>().Length);

        int expected = GameplayEventIds.First;
        foreach (GameplayEventKind kind in Enum.GetValues<GameplayEventKind>())
        {
            Assert.Equal(expected, GameplayEventIds.MessageId(kind));
            Assert.True(GameplayEventIds.TryGetKind((ushort)expected, out GameplayEventKind actual));
            Assert.Equal(kind, actual);
            expected++;
        }

        Assert.Equal(GameplayEventIds.Last + 1, expected);
    }

    [Fact]
    public void CommandRange_IsDisjointFromEventsKeyframesAndHandshake()
    {
        Assert.False(GameplayCommandIds.IsCommand(MessageIds.ServerHello));
        Assert.False(GameplayCommandIds.IsCommand(MessageIds.KeyframeRequest));
        Assert.False(GameplayCommandIds.IsCommand(GameplayEventIds.First));
        Assert.False(GameplayEventIds.IsEvent(GameplayCommandIds.First));
        Assert.False(GameplayEventIds.IsEvent(MessageIds.KeyframeResponse));

        Assert.Equal(9, GameplayEventIds.KeyframeRequest);
        Assert.Equal(10, GameplayEventIds.KeyframeResponse);
        Assert.Equal(SnapshotChannels.KeyframeRequestMessageId, GameplayEventIds.KeyframeRequest);
        Assert.Equal(SnapshotChannels.KeyframeResponseMessageId, GameplayEventIds.KeyframeResponse);
        Assert.True(GameplayCommandIds.Last < GameplayEventIds.First);
    }

    [Fact]
    public void RegistryIds_AreUniqueAcrossEveryGeneratedMessage()
    {
        var ids = new HashSet<ushort>();

        foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
        {
            Assert.True(ids.Add(GameplayCommandIds.MessageId(kind)), kind.ToString());
        }

        foreach (GameplayEventKind kind in Enum.GetValues<GameplayEventKind>())
        {
            Assert.True(ids.Add(GameplayEventIds.MessageId(kind)), kind.ToString());
        }

        Assert.True(ids.Add(GameplayEventIds.KeyframeRequest));
        Assert.True(ids.Add(GameplayEventIds.KeyframeResponse));
        Assert.Equal(37, ids.Count);
    }

    [Fact]
    public void CommandChannels_AreDeclaredOnTheCommandsChannel()
    {
        foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
        {
            ushort id = GameplayCommandIds.MessageId(kind);
            Assert.Equal(MessageChannel.Commands, MessageChannels.Of(id));
            Assert.Equal(MessageChannel.Commands, GameplayChannels.ForCommand(id));
        }

        Assert.Equal(MessageChannel.Commands, GameplayChannels.Commands);
    }

    [Fact]
    public void EventChannels_AreDeclaredOnControl()
    {
        foreach (GameplayEventKind kind in Enum.GetValues<GameplayEventKind>())
        {
            ushort id = GameplayEventIds.MessageId(kind);
            Assert.Equal(MessageChannel.Control, MessageChannels.Of(id));
            Assert.Equal(MessageChannel.Control, GameplayChannels.ForEvent(id));
        }

        Assert.Equal(MessageChannel.Control, GameplayChannels.Events);
    }

    [Fact]
    public void KeyframeChannels_ResolveTheW5DReservation()
    {
        Assert.Equal(MessageChannel.Control, MessageChannels.Of(GameplayEventIds.KeyframeRequest));
        Assert.Equal(MessageChannel.Bulk, MessageChannels.Of(GameplayEventIds.KeyframeResponse));
        Assert.Equal(MessageChannel.Control, GameplayChannels.KeyframeRequest);
        Assert.Equal(MessageChannel.Bulk, GameplayChannels.KeyframeResponse);
    }

    [Fact]
    public void GeneratedEnumValues_MatchTheW3BContracts()
    {
        // The wire enums are generated because Protocol cannot reference
        // Simulation.Contracts. These literals are the W3-B definitions.
        Assert.Equal(0, (int)Direction.None);
        Assert.Equal(1, (int)Direction.Up);
        Assert.Equal(2, (int)Direction.Right);
        Assert.Equal(3, (int)Direction.Down);
        Assert.Equal(4, (int)Direction.Left);

        Assert.Equal(0, (int)MovementMode.Walk);
        Assert.Equal(1, (int)MovementMode.Run);

        Assert.Equal(0, (int)EquipmentSlot.Weapon);
        Assert.Equal(1, (int)EquipmentSlot.Armor);
        Assert.Equal(2, (int)EquipmentSlot.Helmet);
        Assert.Equal(3, (int)EquipmentSlot.Shield);
        Assert.Equal(4, (int)EquipmentSlot.Boots);
        Assert.Equal(5, (int)EquipmentSlot.Accessory);

        Assert.Equal(0, (int)ChatChannel.Local);
        Assert.Equal(1, (int)ChatChannel.Global);
        Assert.Equal(2, (int)ChatChannel.Party);
        Assert.Equal(3, (int)ChatChannel.Trade);
        Assert.Equal(4, (int)ChatChannel.Private);
        Assert.Equal(5, (int)ChatChannel.System);

        Assert.Equal(0, (int)CommandRejectionReason.InvalidState);
        Assert.Equal(1, (int)CommandRejectionReason.OutOfRange);
        Assert.Equal(2, (int)CommandRejectionReason.NotVisible);
        Assert.Equal(3, (int)CommandRejectionReason.OutOfRangeTarget);
        Assert.Equal(4, (int)CommandRejectionReason.OnCooldown);
        Assert.Equal(5, (int)CommandRejectionReason.NotEnoughCurrency);
        Assert.Equal(6, (int)CommandRejectionReason.InventoryFull);
        Assert.Equal(7, (int)CommandRejectionReason.ReservationConflict);
        Assert.Equal(8, (int)CommandRejectionReason.RateLimited);
        Assert.Equal(9, (int)CommandRejectionReason.Unauthorized);
        Assert.Equal(10, (int)CommandRejectionReason.UnknownTarget);
        Assert.Equal(11, (int)CommandRejectionReason.InvalidSequence);
        Assert.Equal(12, (int)CommandRejectionReason.InvalidMessage);

        Assert.Equal(0, (int)PartyChangeKind.Invited);
        Assert.Equal(1, (int)PartyChangeKind.Joined);
        Assert.Equal(2, (int)PartyChangeKind.Left);
        Assert.Equal(3, (int)PartyChangeKind.Kicked);
        Assert.Equal(4, (int)PartyChangeKind.LeaderChanged);
        Assert.Equal(5, (int)PartyChangeKind.Disbanded);
    }
}
