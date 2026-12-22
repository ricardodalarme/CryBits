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
    public void CommandIds_Are11To29ThenAllocateStat()
    {
        Assert.Equal(11, GameplayCommandIds.First);
        Assert.Equal(46, GameplayCommandIds.Last);
        Assert.Equal(20, Enum.GetValues<GameplayCommandKind>().Length);

        int expected = GameplayCommandIds.First;
        foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
        {
            Assert.Equal(expected, GameplayCommandIds.MessageId(kind));
            Assert.True(GameplayCommandIds.TryGetKind((ushort)expected, out GameplayCommandKind actual));
            Assert.Equal(kind, actual);
            // 30..45 belong to events.
            expected = expected == 29 ? 46 : expected + 1;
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
        Assert.True(GameplayCommandIds.Last > GameplayEventIds.Last);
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
        Assert.Equal(38, ids.Count);
    }

    [Fact]
    public void MessageIdRangeBoundaries_AreExact()
    {
        Assert.False(GameplayMessageIds.IsCommand(GameplayMessageIds.FirstCommand - 1));
        Assert.True(GameplayMessageIds.IsCommand(GameplayMessageIds.FirstCommand));
        Assert.True(GameplayMessageIds.IsCommand(GameplayMessageIds.LastCommand));
        Assert.False(GameplayMessageIds.IsCommand(GameplayMessageIds.LastCommand + 1));

        Assert.False(GameplayMessageIds.IsEvent(GameplayMessageIds.FirstEvent - 1));
        Assert.True(GameplayMessageIds.IsEvent(GameplayMessageIds.FirstEvent));
        Assert.True(GameplayMessageIds.IsEvent(GameplayMessageIds.LastEvent));
        Assert.False(GameplayMessageIds.IsEvent(GameplayMessageIds.LastEvent + 1));

        Assert.True(GameplayMessageIds.IsKeyframe(MessageIds.KeyframeRequest));
        Assert.True(GameplayMessageIds.IsKeyframe(MessageIds.KeyframeResponse));
        Assert.False(GameplayMessageIds.IsKeyframe(MessageIds.ProtocolError));
        Assert.False(GameplayMessageIds.IsKeyframe(GameplayMessageIds.FirstCommand));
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
        Assert.Equal(0, (int)WireDirection.None);
        Assert.Equal(1, (int)WireDirection.Up);
        Assert.Equal(2, (int)WireDirection.Right);
        Assert.Equal(3, (int)WireDirection.Down);
        Assert.Equal(4, (int)WireDirection.Left);

        Assert.Equal(0, (int)WireMovementMode.Walk);
        Assert.Equal(1, (int)WireMovementMode.Run);

        Assert.Equal(0, (int)WireEquipmentSlot.Weapon);
        Assert.Equal(1, (int)WireEquipmentSlot.Armor);
        Assert.Equal(2, (int)WireEquipmentSlot.Helmet);
        Assert.Equal(3, (int)WireEquipmentSlot.Shield);
        Assert.Equal(4, (int)WireEquipmentSlot.Boots);
        Assert.Equal(5, (int)WireEquipmentSlot.Accessory);

        Assert.Equal(0, (int)WireChatChannel.Local);
        Assert.Equal(1, (int)WireChatChannel.Global);
        Assert.Equal(2, (int)WireChatChannel.Party);
        Assert.Equal(3, (int)WireChatChannel.Trade);
        Assert.Equal(4, (int)WireChatChannel.Private);
        Assert.Equal(5, (int)WireChatChannel.System);

        Assert.Equal(0, (int)WireCommandRejectionReason.InvalidState);
        Assert.Equal(1, (int)WireCommandRejectionReason.OutOfRange);
        Assert.Equal(2, (int)WireCommandRejectionReason.NotVisible);
        Assert.Equal(3, (int)WireCommandRejectionReason.OutOfRangeTarget);
        Assert.Equal(4, (int)WireCommandRejectionReason.OnCooldown);
        Assert.Equal(5, (int)WireCommandRejectionReason.NotEnoughCurrency);
        Assert.Equal(6, (int)WireCommandRejectionReason.InventoryFull);
        Assert.Equal(7, (int)WireCommandRejectionReason.ReservationConflict);
        Assert.Equal(8, (int)WireCommandRejectionReason.RateLimited);
        Assert.Equal(9, (int)WireCommandRejectionReason.Unauthorized);
        Assert.Equal(10, (int)WireCommandRejectionReason.UnknownTarget);
        Assert.Equal(11, (int)WireCommandRejectionReason.InvalidSequence);
        Assert.Equal(12, (int)WireCommandRejectionReason.InvalidMessage);

        Assert.Equal(0, (int)WirePartyChangeKind.Invited);
        Assert.Equal(1, (int)WirePartyChangeKind.Joined);
        Assert.Equal(2, (int)WirePartyChangeKind.Left);
        Assert.Equal(3, (int)WirePartyChangeKind.Kicked);
        Assert.Equal(4, (int)WirePartyChangeKind.LeaderChanged);
        Assert.Equal(5, (int)WirePartyChangeKind.Disbanded);
    }
}
