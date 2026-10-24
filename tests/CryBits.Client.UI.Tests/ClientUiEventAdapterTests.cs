using CryBits.Client.Runtime.Events;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;
using CryBits.UI.Hud;
using System.Collections.Immutable;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The ADR-044 adapter from the client runtime stream and replica to the typed HUD state.
/// </summary>
public sealed class ClientUiEventAdapterTests
{
    private static readonly EntityKey LocalKey = new(new Guid("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly EntityKey OtherKey = new(new Guid("aaaaaaaa-0000-0000-0000-000000000002"));

    [Fact]
    public void Drain_ProjectsTheReplicaAndTheLocalPlayerIdentity()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        source.Entities.Add(TestGame.Entity(LocalKey, "Aria", hp: 70, maxHp: 140));
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());

        adapter.Drain();

        Assert.Equal("Aria", adapter.ViewState.PlayerName);
        Assert.Equal(7, adapter.ViewState.Level);
        Assert.Equal(new HudVitals(70, 20, 140, 40), adapter.ViewState.Vitals);
        Assert.Equal(500, adapter.ViewState.ExperiencePermille);
        Assert.True(adapter.ViewState.IsAlive);
    }

    [Fact]
    public void ReplicaReset_RebuildsTheEntityMapFromTheReplica()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        source.Entities.Add(TestGame.Entity(OtherKey, "Ann"));
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());

        stream.Publish(ClientEvent.EntitySpawned(1, OtherKey));
        adapter.Drain();
        stream.Publish(ClientEvent.Chat(1, OtherKey, ChatChannel.Local, "before"));
        adapter.Drain();
        Assert.Equal("Ann", adapter.ViewState.Chat[^1].Sender);

        // The keyframe replaced the live set: the replica no longer holds the entity, so the rebuilt map
        // must not carry the old display name.
        source.Entities.Clear();
        stream.Publish(ClientEvent.ReplicaReset(2));
        ImmutableArray<UiNotification> notifications = adapter.Drain();

        // A resync is a diagnostic fact, never a player-visible toast.
        Assert.DoesNotContain(notifications, n => n.Kind == UiNotificationKind.ReplicaReset);
        Assert.Equal(1, adapter.ReplicaResetCount);
        stream.Publish(ClientEvent.Chat(2, OtherKey, ChatChannel.Local, "after"));
        adapter.Drain();
        Assert.Equal(string.Empty, adapter.ViewState.Chat[^1].Sender);
    }

    [Fact]
    public void ReplicaReset_WithANewKeyframe_UsesTheNewEntities()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        source.Entities.Add(TestGame.Entity(LocalKey, "Aria", hp: 100));
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());
        adapter.Drain();

        source.Entities.Clear();
        source.Entities.Add(TestGame.Entity(LocalKey, "Aria", hp: 12));
        source.Entities.Add(TestGame.Entity(OtherKey, "Zed"));
        stream.Publish(ClientEvent.ReplicaReset(9));
        stream.Publish(ClientEvent.EntitySpawned(9, LocalKey));
        adapter.Drain();

        Assert.Equal(12, adapter.ViewState.Vitals.Hp);
    }

    [Fact]
    public void Chat_AppendsLinesAndTracksUnreadUntilMarkedRead()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());

        stream.Publish(ClientEvent.Chat(1, OtherKey, ChatChannel.System, "welcome"));
        stream.Publish(ClientEvent.Chat(2, OtherKey, ChatChannel.Trade, "selling"));
        adapter.Drain();

        Assert.Equal(2, adapter.ViewState.Chat.Length);
        Assert.Equal(HudChatChannel.System, adapter.ViewState.Chat[0].Channel);
        Assert.Equal(HudChatChannel.Trade, adapter.ViewState.Chat[1].Channel);
        Assert.Equal(2, adapter.ViewState.UnreadChatCount);

        adapter.MarkChatRead();
        adapter.Drain();

        Assert.Equal(0, adapter.ViewState.UnreadChatCount);
        Assert.Equal("welcome", adapter.ViewState.Chat[0].Message);
    }

    [Fact]
    public void ChatChannels_MirrorTheRuntimeEnumNumerically()
    {
        Assert.Equal((byte)ChatChannel.Local, (byte)HudChatChannel.Local);
        Assert.Equal((byte)ChatChannel.Global, (byte)HudChatChannel.Global);
        Assert.Equal((byte)ChatChannel.Party, (byte)HudChatChannel.Party);
        Assert.Equal((byte)ChatChannel.Trade, (byte)HudChatChannel.Trade);
        Assert.Equal((byte)ChatChannel.Private, (byte)HudChatChannel.Private);
        Assert.Equal((byte)ChatChannel.System, (byte)HudChatChannel.System);
    }

    [Fact]
    public void Notifications_AreTypedPerEventKind()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());

        stream.Publish(ClientEvent.Damage(1, LocalKey, OtherKey, 12, critical: true));
        stream.Publish(ClientEvent.LevelUp(1, LocalKey, 13));
        stream.Publish(ClientEvent.CommandRejected(1, LocalKey, CommandRejectionReason.OnCooldown));
        stream.Publish(ClientEvent.EntityDied(1, LocalKey, OtherKey));
        stream.Publish(ClientEvent.Party(1, LocalKey, PartyChangeKind.Joined));
        stream.Publish(ClientEvent.Shop(1, LocalKey, default, 2, 50));
        stream.Publish(ClientEvent.Trade(1, LocalKey, OtherKey));

        ImmutableArray<UiNotification> notifications = adapter.Drain();

        Assert.Contains(notifications, n => n.Kind == UiNotificationKind.Damage && n.Message.Contains("Critical", StringComparison.Ordinal));
        Assert.Contains(notifications, n => n.Kind == UiNotificationKind.LevelUp && n.Severity == ViewModels.ToastSeverity.Success);
        Assert.Contains(notifications, n => n.Kind == UiNotificationKind.CommandRejected && n.Severity == ViewModels.ToastSeverity.Warning);
        Assert.Contains(notifications, n => n.Kind == UiNotificationKind.Death && n.Severity == ViewModels.ToastSeverity.Error);
        Assert.Contains(notifications, n => n.Kind == UiNotificationKind.Party);
        Assert.Contains(
            notifications,
            n => n.Kind == UiNotificationKind.Shop && n.Message.Contains("Purchase complete", StringComparison.Ordinal));
        Assert.DoesNotContain(
            notifications,
            n => n.Kind == UiNotificationKind.Shop && n.Message.Contains("Trade complete", StringComparison.Ordinal));
        Assert.Contains(notifications, n => n.Kind == UiNotificationKind.Trade);
    }

    [Fact]
    public void ChatHistory_IsCappedByTheConfiguredLimit()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        var adapter = new ClientUiEventAdapter(
            stream,
            source,
            new FixedItemLabels(),
            new ClientUiOptions { ChatHistoryLimit = 3 });

        for (var index = 0; index < 6; index++)
        {
            stream.Publish(ClientEvent.Chat(
                (ulong)index,
                OtherKey,
                ChatChannel.Local,
                FormattableString.Invariant($"line {index}")));
        }

        adapter.Drain();

        Assert.Equal(3, adapter.ViewState.Chat.Length);
        Assert.Equal("line 5", adapter.ViewState.Chat[^1].Message);
    }

    [Fact]
    public void DroppedEvents_AreCountedAndTheProjectionStillBuilds()
    {
        var stream = new ClientEventStream(capacity: 2);
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        source.Entities.Add(TestGame.Entity(LocalKey, "Aria", hp: 80));
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());

        for (var index = 0; index < 4; index++)
        {
            stream.Publish(ClientEvent.Chat(
                (ulong)index,
                OtherKey,
                ChatChannel.Local,
                FormattableString.Invariant($"line {index}")));
        }

        adapter.Drain();

        Assert.Equal(2, adapter.DroppedEvents);
        Assert.Equal(2, adapter.ViewState.Chat.Length);
        Assert.Equal("line 3", adapter.ViewState.Chat[^1].Message);
        Assert.Equal(80, adapter.ViewState.Vitals.Hp);
    }

    [Fact]
    public void NotificationsForAnotherEntity_DoNotClaimTheLocalPlayerDied()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource { LocalPlayerKey = LocalKey };
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());

        stream.Publish(ClientEvent.EntityDied(1, OtherKey, LocalKey));
        stream.Publish(ClientEvent.LevelUp(1, OtherKey, 9));

        ImmutableArray<UiNotification> notifications = adapter.Drain();

        Assert.DoesNotContain(notifications, n => n.Kind == UiNotificationKind.Death);
        Assert.DoesNotContain(notifications, n => n.Kind == UiNotificationKind.LevelUp);
    }

    [Fact]
    public void Hotbar_ProjectsTheLocalInventoryWithLabels()
    {
        var stream = new ClientEventStream();
        var source = new FakeReplicaSource
        {
            LocalPlayerKey = LocalKey,
            Inventory = TestGame.InventoryWithOneItem(),
        };
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels { Label = "Potion" }, new ClientUiOptions());

        adapter.Drain();

        Assert.Equal(2, adapter.ViewState.Hotbar.Length);
        Assert.Equal("Potion", adapter.ViewState.Hotbar[0].Label);
        Assert.Equal(3, adapter.ViewState.Hotbar[0].Amount);
        Assert.True(adapter.ViewState.Hotbar[1].IsEmpty);
        Assert.NotNull(adapter.LocalInventory);
    }

    [Fact]
    public void TargetName_IsSetByTheHost()
    {
        var stream = new ClientEventStream();
        var adapter = new ClientUiEventAdapter(
            stream,
            new FakeReplicaSource { LocalPlayerKey = LocalKey },
            new FixedItemLabels(),
            new ClientUiOptions());

        adapter.SetTarget("Rat");
        adapter.Drain();

        Assert.Equal("Rat", adapter.ViewState.TargetName);
        Assert.True(HudBinder.IsVisible(HudVisibility.WhileHasTarget, adapter.ViewState));
    }
}
