using CryBits.Core.Time;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Combat;
using CryBits.Testing;
using CryBits.Client;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Components;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;

namespace CryBits.EndToEnd.Tests;

/// <summary>Regressions for the online session flow.</summary>
public sealed class LiveSessionTests
{
    private static readonly Guid Zone = HostTestKit.Zone;
    private static readonly Guid CharacterId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AccountId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public async Task ClientHello_carries_the_generated_protocol_schema_hash()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions();
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());

        LiveClientSession session = HostTestKit.Session(options, factory);
        await session.Link.ConnectAsync(TestContext.Current.CancellationToken);

        FakeClientConnection.SentFrame hello = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.ClientHello);
        Assert.True(MessageRegistry.TryRead(MessageIds.ClientHello, hello.Payload, out object? decoded));
        var value = Assert.IsType<ClientHello>(decoded);
        Assert.Equal(NetworkContract.Hash, value.ContractHash);
    }

    [Fact]
    public async Task Login_advances_from_authenticating_to_character_select()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions();
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResultValue());

        LiveClientSession session = HostTestKit.Session(options, factory);
        ClientCommandResult result = await session.Accounts.LoginAsync(
            "hero",
            "secret",
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.CharacterSelect, session.Session.State);

        CharacterListResult characters = await session.Characters.ListCharactersAsync(TestContext.Current.CancellationToken);
        Assert.True(characters.Succeeded);
        Assert.Single(characters.Characters);
        Assert.Equal(CharacterId.ToString("D"), characters.Characters[0].Id);
    }

    [Fact]
    public async Task Selecting_a_character_activates_the_loaded_revision()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions();
        ContentRevision revision = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));
        var cache = new ContentCache();
        var active = new ActiveContent();
        var loader = new StubContentLoader(cache, revision);

        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResultValue());
        connection.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(revision.Value, 1, ContentHash.FromUtf8("manifest"), HostTestKit.Zone));

        LiveClientSession session = HostTestKit.Session(options, factory, loader, cache, active);
        await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken);
        ClientCommandResult selected = await session.Characters.SelectCharacterAsync(
            CharacterId.ToString("D"),
            TestContext.Current.CancellationToken);

        Assert.True(selected.Succeeded, selected.Error);
        Assert.Equal(revision, cache.ActiveRevision);
        Assert.Equal(revision, active.Revision);
        Assert.Equal(revision, session.Characters.ContentRevision);
        Assert.NotNull(active.Snapshot);
    }

    [Fact]
    public async Task Keyframe_gap_requests_a_keyframe_and_applies_the_response()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        LiveClientSession session = await ActiveSessionAsync(factory, connection);

        connection.EnqueueRaw(
            ChannelKind.Snapshots,
            0,
            MessageChannel.Snapshots,
            SnapshotTestKit.Delta(Zone, 5, 99));


        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return connection.Sends.Any(frame => frame.MessageId == MessageIds.KeyframeRequest);
            },
            "the client did not request a keyframe after a baseline gap");

        connection.EnqueueRaw(
            ChannelKind.Bulk,
            MessageIds.KeyframeResponse,
            MessageChannel.Bulk,
            SnapshotTestKit.KeyframeResponse(Zone, 6, SnapshotTestKit.EmptyKeyframe(Zone, 6)));

        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return session.Replication.SnapshotCount > 0;
            },
            "the keyframe response was never applied");
    }

    [Fact]
    public async Task Disconnect_then_login_and_reconnect_use_a_fresh_lifetime()
    {
        ClientCompositionOptions options = HostTestKit.OnlineOptions();
        var factory = new ScriptedConnectionFactory();

        FakeClientConnection first = factory.Enqueue();
        first.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());
        first.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResultValue());

        LiveClientSession session = HostTestKit.Session(options, factory);
        Assert.True((await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken)).Succeeded);

        Assert.True((await session.DisconnectAsync(TestContext.Current.CancellationToken)).Succeeded);

        FakeClientConnection second = factory.Enqueue();
        second.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());
        second.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResultValue());

        ClientCommandResult loggedInAgain = await session.Accounts.LoginAsync(
            "hero",
            "secret",
            TestContext.Current.CancellationToken);
        Assert.True(loggedInAgain.Succeeded, loggedInAgain.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.CharacterSelect, session.Session.State);

        Assert.True((await session.DisconnectAsync(TestContext.Current.CancellationToken)).Succeeded);

        FakeClientConnection third = factory.Enqueue();
        third.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());

        ClientCommandResult reconnected = await session.ReconnectAsync(TestContext.Current.CancellationToken);
        Assert.True(reconnected.Succeeded, reconnected.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.Authenticating, session.Session.State);
    }

    [Fact]
    public async Task Chat_uses_one_frame_sequence_starting_at_one()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        LiveClientSession session = await ActiveSessionAsync(factory, connection);
        var key = new EntityKey(CharacterId);

        connection.EnqueueRaw(
            ChannelKind.Bulk,
            MessageIds.KeyframeResponse,
            MessageChannel.Bulk,
            SnapshotTestKit.KeyframeResponse(
                Zone,
                1,
                SnapshotTestKit.PlayerKeyframe(Zone, key, 1, 1)));


        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return session.Runtime.Synchronizer.World.TryGet(key, out _);
            },
            $"the local player never appeared in the replica (snapshots={session.Replication.SnapshotCount}, decode={session.Decoder.Failures})");

        Assert.Equal(new EntityKey(CharacterId), session.LocalPlayer.Key);

        Assert.True((await session.Commands.SendChatAsync("one", TestContext.Current.CancellationToken)).Succeeded);
        Assert.True((await session.Commands.SendChatAsync("two", TestContext.Current.CancellationToken)).Succeeded);

        FakeClientConnection.SentFrame[] chats = connection.Sends
            .Where(frame => frame.MessageId == MessageIds.ModuleCommand)
            .ToArray();

        Assert.Equal(2, chats.Length);
        Assert.Equal(1u, chats[0].Sequence);
        Assert.Equal(2u, chats[1].Sequence);

        for (var index = 0; index < chats.Length; index++)
        {
            Assert.True(MessageRegistry.TryRead(MessageIds.ModuleCommand, chats[index].Payload, out object? decoded));
            var chat = Assert.IsType<ModuleCommand>(decoded);
            Assert.Equal(chats[index].Sequence, chat.Sequence);
        }
    }

    [Fact]
    public async Task Receive_loop_coalesces_snapshots_to_the_newest()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        LiveClientSession session = await ActiveSessionAsync(factory, connection);

        for (uint sequence = 1; sequence <= 3; sequence++)
        {
            connection.EnqueueRaw(
                ChannelKind.Snapshots,
                0,
                MessageChannel.Snapshots,
                SnapshotTestKit.EmptyKeyframe(Zone, sequence));
        }


        await WaitUntilAsync(
            () => session.Replication.HasPendingSnapshot && session.Replication.CoalescedSnapshots > 0,
            "the receive loop did not coalesce the snapshots");

        session.Pump();
        Assert.Equal(1, session.Replication.SnapshotCount);
        Assert.False(session.Replication.HasPendingSnapshot);
    }

    [Fact]
    public async Task Control_facts_are_published_to_the_event_stream()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        LiveClientSession session = await ActiveSessionAsync(factory, connection);

        connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(new DamageDealtEvent(
                new EntityHandle(1, 1), new EntityHandle(2, 1), 17, Critical: true, new Tick(3))));


        ClientEventReader reader = session.Runtime.Events.Subscribe();

        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return session.Messages.EventCount > 0;
            },
            "the damage fact was never published");

        Assert.True(reader.TryRead(out ClientEvent published));
        Assert.Equal(ClientEventKind.Damage, published.Kind);
        Assert.Equal(17, published.Amount);
    }

    [Fact]
    public async Task Dialogue_control_facts_reach_the_client_event_stream()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        LiveClientSession session = await ActiveSessionAsync(factory, connection);

        var key = new EntityKey(CharacterId);
        const uint alias = 1;
        connection.EnqueueRaw(
            ChannelKind.Bulk,
            MessageIds.KeyframeResponse,
            MessageChannel.Bulk,
            SnapshotTestKit.KeyframeResponse(
                Zone,
                1,
                SnapshotTestKit.PlayerKeyframe(Zone, key, alias, 1)));

        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return session.Runtime.Synchronizer.World.TryGet(key, out _);
            },
            "the local player never appeared in the replica");

        var speaker = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var dialogue = Guid.Parse("55555555-5555-5555-5555-555555555555");
        ClientEventReader reader = session.Runtime.Events.Subscribe();

        connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(new DialogueShownEvent(
                new EntityHandle(alias, 1), new(speaker), new(dialogue), 2, 41, new Tick(12))));
        connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(new DialogueClosedEvent(new EntityHandle(alias, 1), new Tick(13))));

        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return reader.PendingCount >= 2;
            },
            "the dialogue facts were never published");

        var events = new List<ClientEvent>();
        Assert.Equal(2, reader.Drain(events));

        var shown = Assert.Single(events, static item => item.Kind == ClientEventKind.DialogueShown);
        Assert.Equal(key, shown.Subject);
        Assert.Equal(speaker, shown.SpeakerId.Value);
        Assert.Equal(dialogue, shown.DialogueId.Value);
        Assert.Equal(2, shown.Amount);
        Assert.Equal(41, shown.Detail);
        Assert.Equal(12ul, shown.ServerTick);

        var closed = Assert.Single(events, static item => item.Kind == ClientEventKind.DialogueClosed);
        Assert.Equal(key, closed.Subject);
        Assert.Equal(13ul, closed.ServerTick);
        Assert.Equal(0, session.Decoder.Failures);
    }

    [Fact]
    public async Task Local_player_key_is_exposed_to_the_ui()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        LiveClientSession session = await ActiveSessionAsync(factory, connection);


        Assert.Equal(new EntityKey(CharacterId), session.LocalPlayer.Key);
    }

    private static async Task EnterActiveAsync(
        LiveClientSession session,
        FakeClientConnection connection,
        StubContentLoader loader)
    {
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResultValue());
        connection.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(loader.Revision.Value, 1, ContentHash.FromUtf8("manifest"), Guid.Empty));

        await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken);
        ClientCommandResult selected = await session.Characters.SelectCharacterAsync(
            CharacterId.ToString("D"),
            TestContext.Current.CancellationToken);

        Assert.True(selected.Succeeded, selected.Error);
        Assert.True(session.IsActive);
    }

    /// <summary>Starts a live session; frames a test enqueues afterwards reach the receive loop.</summary>
    private static async Task<LiveClientSession> ActiveSessionAsync(
        ScriptedConnectionFactory factory,
        FakeClientConnection connection)
    {
        var cache = new ContentCache();
        var loader = new StubContentLoader(cache, new ContentRevision(Guid.Parse("55555555-5555-5555-5555-555555555555")));
        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), factory, loader, cache);
        await EnterActiveAsync(session, connection, loader);
        return session;
    }

    private static ServerHello ServerHelloValue() =>
        new(
            Guid.Parse("66666666-6666-6666-6666-666666666666"),
            30,
            30,
            ContentHash.FromUtf8("manifest"),
            0,
            (ulong)ProtocolCapabilities.Snapshots);

    private static AuthResult AuthResultValue()
    {
        var characters = new CryBits.Networking.Messages.CharacterSummary[8];
        characters[0] = new CryBits.Networking.Messages.CharacterSummary(
            CharacterId,
            "Hero",
            Guid.Parse("77777777-7777-7777-7777-777777777777"),
            1);

        for (var index = 1; index < characters.Length; index++)
        {
            characters[index] = new CryBits.Networking.Messages.CharacterSummary(
                Guid.Empty,
                string.Empty,
                Guid.Empty,
                0);
        }

        return new AuthResult(AccountId, [.. characters], 0);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string detail)
    {
        var deadline = TimeProvider.System.GetTimestamp()
            + (long)(TimeProvider.System.TimestampFrequency * 10);

        while (TimeProvider.System.GetTimestamp() < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException(detail);
    }

    private sealed class StubContentLoader : IContentSnapshotLoader
    {
        private readonly ContentCache _cache;
        private readonly ContentRevision _revision;
        private readonly byte[] _bundle = "bundle-bytes"u8.ToArray();

        public ContentRevision Revision => _revision;

        public StubContentLoader(ContentCache cache, ContentRevision revision)
        {
            _cache = cache;
            _revision = revision;
        }

        public Task<ContentSnapshotLoadResult> LoadAsync(
            ContentRevision revision,
            CancellationToken ct = default)
        {
            ContentHash hash = ContentHash.From(_bundle);
            ContentCacheResult cached = _cache.Store(revision, hash, _bundle);
            Assert.True(cached.Success);

            var snapshot = new ContentSnapshot(
                revision,
                ContentSchemaVersion.Current,
                DefinitionSet.Empty,
                MapCatalog.Empty,
                AssetCatalog.Empty,
                GameRules.Default,
                LocalizationSet.Empty);

            return Task.FromResult(ContentSnapshotLoadResult.Ok(snapshot, hash));
        }
    }
}
