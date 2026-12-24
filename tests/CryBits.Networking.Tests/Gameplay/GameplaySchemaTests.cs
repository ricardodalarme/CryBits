using CryBits.Contracts.Events;
using CryBits.Contracts.Components;
using CryBits.Contracts.Commands;
using CryBits.Content.Definitions;
using CryBits.Networking.Commands;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Tests.Gameplay;

/// <summary>
/// Locks the gameplay schema surface: append-only ids, contiguous ranges, and the
/// channel table the framing layer relies on.
/// </summary>
public sealed class GameplaySchemaTests
{
    [Fact]
    public void CommandIds_Are11To29ThenTheLaterAdditions()
    {
        Assert.Equal(11, GameplayCommandIds.First);
        Assert.Equal(62, GameplayCommandIds.Last);
        Assert.Equal(28, Enum.GetValues<GameplayCommandKind>().Length);

        int expected = GameplayCommandIds.First;
        foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
        {
            Assert.Equal(expected, GameplayCommandIds.MessageId(kind));
            Assert.True(GameplayCommandIds.TryGetKind((ushort)expected, out GameplayCommandKind actual));
            Assert.Equal(kind, actual);
            // 30..45, 48..49, and 52..56 belong to events.
            expected = expected switch
            {
                21 => 23,
                29 => 46,
                47 => 50,
                51 => 54,
                54 => 57,
                59 => 61,
                _ => expected + 1,
            };
        }

        Assert.Equal(GameplayCommandIds.Last + 1, expected);
    }

    [Fact]
    public void EventIds_AreContiguousFrom30To45ThenTheLaterEvents()
    {
        Assert.Equal(30, GameplayEventIds.First);
        Assert.Equal(63, GameplayEventIds.Last);
        Assert.Equal(24, Enum.GetValues<GameplayEventKind>().Length);

        int expected = GameplayEventIds.First;
        foreach (GameplayEventKind kind in Enum.GetValues<GameplayEventKind>())
        {
            Assert.Equal(expected, GameplayEventIds.MessageId(kind));
            Assert.True(GameplayEventIds.TryGetKind((ushort)expected, out GameplayEventKind actual));
            Assert.Equal(kind, actual);
            // 46, 47, 50, 51, 57..59, 61 and 62 are commands.
            expected = expected switch
            {
                45 => 48,
                49 => 52,
                53 => 55,
                56 => 60,
                60 => 63,
                _ => expected + 1,
            };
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
        Assert.False(GameplayEventIds.IsEvent(GameplayCommandIds.Last));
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
        Assert.Equal(54, ids.Count);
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
        Assert.Equal(6, (int)PartyChangeKind.Declined);
    }
}
