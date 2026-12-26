using CryBits.Core.Time;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Combat;
using CryBits.Testing;
using CryBits.Contracts.Characters;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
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
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Server.Replication;
using System.Buffers;
using ItemDefinition = CryBits.Content.Definitions.ItemDefinition;
using ProtocolEntityKind = CryBits.Contracts.Common.EntityKind;

namespace CryBits.EndToEnd.Tests;

/// <summary>
/// Drives the real client session through login, character select, world entry, movement, combat,
/// looting, level-up, disconnect, and reconnect over a scripted connection.
/// </summary>
public sealed class EndToEndSessionFlowTests
{
    private static readonly Guid Zone = HostTestKit.Zone;
    private static readonly Guid AccountId = Guid.Parse("0a0a0a0a-0a0a-4a0a-8a0a-0a0a0a0a0a0a");
    private static readonly Guid CharacterId = Guid.Parse("0c0c0c0c-0c0c-4c0c-8c0c-0c0c0c0c0c0c");
    private static readonly Guid ItemId = Guid.Parse("0d0d0d0d-0d0d-4d0d-8d0d-0d0d0d0d0d0d");
    private static readonly Guid MapIdValue = Guid.Parse("0b0b0b0b-0b0b-4b0b-8b0b-0b0b0b0b0b0b");
    private static readonly ContentRevision Revision = new(Guid.Parse("0f0f0f0f-0f0f-4f0f-8f0f-0f0f0f0f0f0f"));

    [Fact]
    public async Task Login_select_enter_world_move_attack_loot_levelup_save_reconnect()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClientCompositionOptions options = HostTestKit.OnlineOptions();
        var cache = new ContentCache();
        var active = new ActiveContent();
        var loader = new StubContentLoader(cache, Revision);

        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResultValue());
        connection.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(Revision.Value, 1, ContentHash.FromUtf8("manifest"), HostTestKit.Zone));

        LiveClientSession session = HostTestKit.Session(options, factory, loader, cache, active);

        // 1. Login advances to character select and exposes the character list.
        ClientCommandResult login = await session.Accounts.LoginAsync("hero", "secret", ct);
        Assert.True(login.Succeeded, login.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.CharacterSelect, session.Session.State);
        CharacterListResult characters = await session.Characters.ListCharactersAsync(ct);
        Assert.True(characters.Succeeded);
        Assert.Single(characters.Characters);
        Assert.Equal(CharacterId.ToString("D"), characters.Characters[0].Id);

        // 2. Selecting activates the announced revision and enters the zone.
        ClientCommandResult selected = await session.Characters.SelectCharacterAsync(CharacterId.ToString("D"), ct);
        Assert.True(selected.Succeeded, selected.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.Active, session.Session.State);
        Assert.Equal(Revision, cache.ActiveRevision);
        Assert.Equal(Revision, active.Revision);
        Assert.Equal(Revision, session.Characters.ContentRevision);
        Assert.Contains(connection.Sends, frame => frame.MessageId == MessageIds.SelectCharacter);
        Assert.Contains(connection.Sends, frame => frame.MessageId == MessageIds.ZoneReady);

        // 3. Enter world: the keyframe spawns the local player and a ground item.
        EntityKey playerKey = EntityKey.New();
        EntityKey groundKey = EntityKey.New();
        const uint playerAlias = 7;
        const uint groundAlias = 8;

        connection.EnqueueRaw(
            ChannelKind.Snapshots,
            0,
            MessageChannel.Snapshots,
            BuildKeyframe(playerKey, playerAlias, groundKey, groundAlias));

        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return session.Runtime.Synchronizer.World.TryGet(playerKey, out _)
                    && session.Runtime.Synchronizer.World.TryGet(groundKey, out _);
            },
            "the keyframe never spawned the player and ground item");

        Assert.Equal(2, session.Runtime.Synchronizer.World.Count);

        // 4. Move, attack, and pickup travel as one monotonic command sequence on framed messages.
        await session.Commands.SendCommandFrameAsync(MoveFrame(playerAlias, 1, Direction.Right), ct);
        await session.Commands.SendCommandFrameAsync(AttackFrame(playerAlias, 2, playerAlias), ct);
        await session.Commands.SendCommandFrameAsync(PickupFrame(playerAlias, 3, groundAlias), ct);

        AssertCommand(connection, 1, MessageIds.Move);
        AssertCommand(connection, 2, MessageIds.ModuleCommand);
        AssertCommand(connection, 3, MessageIds.ModuleCommand);

        // A delta acknowledges all three commands, moves the player, despawns the picked-up ground item,
        // and updates the inventory to the looted stack.
        var inventory = InventoryState.Empty.WithSlot(
            0,
            new ItemStack(new ContentId<ItemDefinition>(ItemId), 2));
        connection.EnqueueRaw(
            ChannelKind.Snapshots,
            0,
            MessageChannel.Snapshots,
            BuildDelta(
                sequence: 2,
                baseline: 1,
                ack: 3,
                playerAlias,
                new TilePosition(11, 10),
                inventory,
                despawnAlias: groundAlias));

        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                if (!session.Runtime.Synchronizer.World.TryGet(playerKey, out ReplicaEntity? player))
                {
                    return false;
                }

                return player.Position.Tile == new TilePosition(11, 10)
                    && player.Inventory is { UsedSlotCount: 1 };
            },
            "the loot delta never moved the player or updated the inventory");

        Assert.True(session.Runtime.Synchronizer.World.TryGet(playerKey, out ReplicaEntity? local));
        Assert.Equal(new TilePosition(11, 10), local!.Position.Tile);
        Assert.Equal(ItemId, local.Inventory![0].Item.Value);
        Assert.Equal(2, local.Inventory[0].Amount);
        Assert.False(session.Runtime.Synchronizer.World.TryGet(groundKey, out _));
        Assert.Equal(1, session.Runtime.Synchronizer.World.Count);

        // The pickup fact is ignored by the UI event mapping without being counted as a decode failure.
        connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(new ItemPickedUpEvent(
                new EntityHandle(playerAlias, 1), new EntityHandle(groundAlias, 1), new Tick(2))));
        session.Pump();
        Assert.Equal(0, session.Decoder.Failures);

        // 5. Level-up is published as an immutable event keyed by the durable player identity.
        ClientEventReader reader = session.Runtime.Events.Subscribe();
        long eventsBefore = session.Messages.EventCount;
        connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(new LevelUpEvent(new EntityHandle(playerAlias, 1), 5, new Tick(3))));
        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return session.Messages.EventCount > eventsBefore;
            },
            "the level-up fact was never published");

        var events = new List<ClientEvent>();
        while (reader.TryRead(out ClientEvent published))
        {
            events.Add(published);
        }

        ClientEvent levelUp = Assert.Single(events, item => item.Kind == ClientEventKind.LevelUp);
        Assert.Equal(playerKey, levelUp.Subject);
        Assert.Equal(5, levelUp.Amount);

        // 6. Disconnect flushes the session lifetime; the server-side save path is covered by the offline
        //    loopback test, and the client must release the connection cleanly.
        ClientCommandResult disconnected = await session.DisconnectAsync(ct);
        Assert.True(disconnected.Succeeded, disconnected.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.Disconnected, session.Session.State);
        Assert.False(connection.IsConnected);

        // 7. Reconnect starts a fresh lifetime: reset state, new handshake, new world, new entity.
        FakeClientConnection second = factory.Enqueue();
        second.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHelloValue());
        second.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResultValue());
        second.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(Revision.Value, 1, ContentHash.FromUtf8("manifest"), HostTestKit.Zone));

        ClientCommandResult reconnected = await session.ReconnectAsync(ct);
        Assert.True(reconnected.Succeeded, reconnected.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.Authenticating, session.Session.State);
        Assert.Equal(0, session.Runtime.Synchronizer.World.Count);
        Assert.Equal(ContentRevision.Empty, session.Characters.ContentRevision);

        ClientCommandResult loggedInAgain = await session.Accounts.LoginAsync("hero", "secret", ct);
        Assert.True(loggedInAgain.Succeeded, loggedInAgain.Error);
        ClientCommandResult selectedAgain = await session.Characters.SelectCharacterAsync(CharacterId.ToString("D"), ct);
        Assert.True(selectedAgain.Succeeded, selectedAgain.Error);
        Assert.Equal(CryBits.Client.Connection.ClientSessionState.Active, session.Session.State);

        EntityKey newPlayerKey = EntityKey.New();
        second.EnqueueRaw(
            ChannelKind.Snapshots,
            0,
            MessageChannel.Snapshots,
            BuildKeyframe(newPlayerKey, playerAlias, EntityKey.New(), groundAlias + 1));

        await WaitUntilAsync(
            () =>
            {
                session.Pump();
                return session.Runtime.Synchronizer.World.TryGet(newPlayerKey, out _);
            },
            "the reconnect keyframe never spawned the new player");

        Assert.False(session.Runtime.Synchronizer.World.TryGet(playerKey, out _));
        Assert.Equal(2, session.Runtime.Synchronizer.World.Count);
        Assert.Equal(0, session.Decoder.Failures);

        await session.DisposeAsync();
    }

    private static void AssertCommand(FakeClientConnection connection, uint sequence, ushort messageId)
    {
        FakeClientConnection.SentFrame frame = Assert.Single(
            connection.Sends,
            sent => sent.Sequence == sequence);
        Assert.Equal(messageId, frame.MessageId);
        Assert.Equal(MessageChannel.Commands, frame.Channel);
    }

    private static ReadOnlyMemory<byte> MoveFrame(uint alias, uint sequence, Direction direction)
    {
        var payload = new ArrayBufferWriter<byte>();
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.Move,
                new Move(alias, sequence, CryBits.Contracts.Movement.Free.Heading.FromVector(direction.Delta().X, direction.Delta().Y).Value, MovementMode.Walk),
                payload));
        return Frame(MessageIds.Move, sequence, payload.WrittenMemory);
    }

    private static ReadOnlyMemory<byte> AttackFrame(uint alias, uint sequence, uint target) =>
        ModuleFrame(sequence, ModuleFrames.Command(alias, sequence, new Attack(new EntityHandle(target, 1))));

    private static ReadOnlyMemory<byte> PickupFrame(uint alias, uint sequence, uint groundItem) =>
        ModuleFrame(sequence, ModuleFrames.Command(alias, sequence, new PickUpItem(new EntityHandle(groundItem, 1))));

    private static ReadOnlyMemory<byte> ModuleFrame(uint sequence, ModuleCommand command)
    {
        var payload = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(MessageIds.ModuleCommand, command, payload));
        return Frame(MessageIds.ModuleCommand, sequence, payload.WrittenMemory);
    }

    private static byte[] Frame(ushort messageId, uint sequence, ReadOnlyMemory<byte> payload)
    {
        var framed = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, MessageChannel.Commands, sequence, payload.Span),
            payload.Span);
        return framed.WrittenSpan.ToArray();
    }

    private static byte[] BuildKeyframe(
        EntityKey playerKey,
        uint playerAlias,
        EntityKey groundKey,
        uint groundAlias)
    {
        var map = new MapId(MapIdValue);
        var playerTile = new TilePosition(10, 10);

        var player = new SnapshotComponentSetWriter();
        player.WritePosition(new Position(map, WorldPosition.FromTile(playerTile), Direction.Down));
        player.WriteMovement(new MovementState(
            0,
            MovementMode.Walk,
            32,
            Moving: false));
        player.WriteVitals(new CryBits.Contracts.Vitals.VitalPools(100, 50, 100, 50));
        player.WriteAppearance(new Appearance(
            new AssetId(Guid.Parse("88888888-8888-8888-8888-888888888888")),
            2,
            1,
            2,
            3));
        player.WritePlayerProfile(new PlayerProfile(CryBits.Core.Collections.FixedString64.From("Hero"), default, 0));
        player.WriteInventory(InventoryState.Empty);

        var groundTile = new TilePosition(11, 10);
        var ground = new SnapshotComponentSetWriter();
        ground.WritePosition(new Position(map, WorldPosition.FromTile(groundTile), Direction.None));
        ground.WriteAppearance(new Appearance(
            new AssetId(Guid.Parse("77777777-7777-7777-7777-777777777777")),
            0,
            0,
            0,
            0));
        ground.WriteGroundItem(new GroundItem(new ContentId<ItemDefinition>(ItemId), 2, 0));

        var writer = new ArrayBufferWriter<byte>();
        SnapshotCodec.Write(
            writer,
            new SnapshotHeader(1, 1, 0, 0, new ZoneId(Zone), SnapshotFlags.Keyframe),
            [
                new EntitySpawnSnapshot(new WireEntityId(playerAlias), playerKey, ProtocolEntityKind.Player, player.ToMemory()),
                new EntitySpawnSnapshot(new WireEntityId(groundAlias), groundKey, ProtocolEntityKind.GroundItem, ground.ToMemory()),
            ],
            [],
            []);
        return writer.WrittenSpan.ToArray();
    }

    private static byte[] BuildDelta(
        uint sequence,
        uint baseline,
        uint ack,
        uint playerAlias,
        TilePosition tile,
        InventoryState inventory,
        uint despawnAlias)
    {
        var map = new MapId(MapIdValue);
        var components = new SnapshotComponentSetWriter();
        components.WritePosition(new Position(map, WorldPosition.FromTile(tile), Direction.Right));
        components.WriteInventory(inventory);

        var writer = new ArrayBufferWriter<byte>();
        SnapshotCodec.Write(
            writer,
            new SnapshotHeader(sequence, sequence, baseline, ack, new ZoneId(Zone), SnapshotFlags.None),
            [],
            [new EntityUpdateSnapshot(new WireEntityId(playerAlias), components.Mask, components.ToMemory())],
            [new EntityDespawnSnapshot(new WireEntityId(despawnAlias))]);
        return writer.WrittenSpan.ToArray();
    }

    private static ServerHello ServerHelloValue() =>
        new(
            Guid.Parse("06060606-0606-4606-8606-060606060606"),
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
            Guid.Parse("07070707-0707-4707-8707-070707070707"),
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

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        string detail,
        Func<string>? diagnostics = null)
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

        throw new TimeoutException(diagnostics is null ? detail : $"{detail} ({diagnostics()})");
    }

    private sealed class StubContentLoader : IContentSnapshotLoader
    {
        private readonly ContentCache _cache;
        private readonly ContentRevision _revision;
        private readonly byte[] _bundle = "bundle-bytes"u8.ToArray();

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
