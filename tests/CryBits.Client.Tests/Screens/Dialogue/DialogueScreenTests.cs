using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Core.Time;
using CryBits.Contracts.Modules.Wire;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Contracts.Common;
using CryBits.Testing;
using CryBits.Client.Dialogues;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Dialogue;

/// <summary>The dialogue panel filters offered choices, shows localized text and sends answers.</summary>
public sealed class DialogueScreenTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Dialogue_shown_offers_only_the_masked_choices_and_localized_text()
    {
        (ScreenList screens, ClientRuntime runtime) = Offline();

        runtime.Publish(ClientEvent.DialogueShown(
            1,
            Local,
            ClientContentFixture.Merchant,
            ClientContentFixture.MerchantDialogue,
            node: 0,
            choices: 0b101));
        screens.Update();

        Assert.True(screens.Get<DialogueWindow>().IsOpen);
        Assert.False(screens.Get<DialogueWindow>().DialogueSingleLine);
        Assert.Equal("Bruno", screens.Get<DialogueWindow>().DialogueSpeaker);
        Assert.Equal("Careful out east. The spiders are hungry.", screens.Get<DialogueWindow>().DialogueText);
        Assert.Equal([0, 2], screens.Get<DialogueWindow>().DialogueChoices.Select(static choice => choice.Choice));
        Assert.Equal(["Trade", "Goodbye"], screens.Get<DialogueWindow>().DialogueChoices.Select(static choice => choice.Text));
        Assert.Equal(0, screens.Get<DialogueWindow>().SelectedDialogueChoice);
        Assert.True(screens.Bindings.Flags["dialogue.visible"]());
        Assert.Equal("Bruno", screens.Bindings.Values["dialogue.speaker"]());
        Assert.Equal("Careful out east. The spiders are hungry.", screens.Bindings.Values["dialogue.text"]());

        IReadOnlyList<CryBits.Client.Interface.ListEntry> rows = screens.Bindings.Lists["dialogue.choices"]();
        Assert.Equal(2, rows.Count);
        Assert.StartsWith("> 1. Trade", rows[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("  2. Goodbye", rows[1].Text, StringComparison.Ordinal);

        screens.Get<DialogueWindow>().MoveDialogueSelection(1);
        Assert.Equal(1, screens.Get<DialogueWindow>().SelectedDialogueChoice);
        Assert.StartsWith("  1. Trade", screens.Bindings.Lists["dialogue.choices"]()[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("> 2. Goodbye", screens.Bindings.Lists["dialogue.choices"]()[1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Choice_bits_beyond_the_node_choices_are_ignored()
    {
        (ScreenList screens, ClientRuntime runtime) = Offline();

        runtime.Publish(ClientEvent.DialogueShown(
            1,
            Local,
            ClientContentFixture.Merchant,
            ClientContentFixture.MerchantDialogue,
            node: 0,
            choices: 0xFF));
        screens.Update();

        Assert.True(screens.Get<DialogueWindow>().IsOpen);
        Assert.Equal([0, 1, 2], screens.Get<DialogueWindow>().DialogueChoices.Select(static choice => choice.Choice));
    }

    [Fact]
    public void Out_of_range_and_unknown_dialogue_events_are_ignored_safely()
    {
        (ScreenList screens, ClientRuntime runtime) = Offline();

        runtime.Publish(ClientEvent.DialogueShown(
            1,
            Local,
            ClientContentFixture.Merchant,
            new ContentId<DialogueDefinition>(Guid.Parse("99999999-9999-4999-8999-999999999999")),
            node: 0,
            choices: 1));
        runtime.Publish(ClientEvent.DialogueShown(
            2,
            Local,
            ClientContentFixture.Merchant,
            ClientContentFixture.MerchantDialogue,
            node: 99,
            choices: 1));
        runtime.Publish(ClientEvent.DialogueShown(
            3,
            Local,
            new ContentId<NpcDefinition>(Guid.Parse("99999999-9999-4999-8999-999999999999")),
            default,
            node: 0,
            choices: 0));
        runtime.Publish(ClientEvent.DialogueClosed(4, Local));
        runtime.Publish(ClientEvent.DialogueShown(
            5,
            SnapshotFactory.NewKey(0x77),
            ClientContentFixture.Merchant,
            ClientContentFixture.MerchantDialogue,
            node: 0,
            choices: 1));
        screens.Update();

        Assert.False(screens.Get<DialogueWindow>().IsOpen);
        Assert.Empty(screens.Get<DialogueWindow>().DialogueChoices);
        Assert.Equal(string.Empty, screens.Get<DialogueWindow>().DialogueSpeaker);
        Assert.Equal(string.Empty, screens.Get<DialogueWindow>().DialogueText);
    }

    [Fact]
    public void Single_line_dialogue_closes_with_confirm_or_cancel_without_sending()
    {
        (ScreenList screens, ClientRuntime runtime) = Offline();

        runtime.Publish(ClientEvent.DialogueShown(
            1,
            Local,
            ClientContentFixture.Villager,
            default,
            node: 0,
            choices: 0));
        screens.Update();

        Assert.True(screens.Get<DialogueWindow>().IsOpen);
        Assert.True(screens.Get<DialogueWindow>().DialogueSingleLine);
        Assert.Equal("Lia", screens.Get<DialogueWindow>().DialogueSpeaker);
        Assert.Equal("Take a friend with you. Please.", screens.Get<DialogueWindow>().DialogueText);
        Assert.Empty(screens.Get<DialogueWindow>().DialogueChoices);
        Assert.Equal(-1, screens.Get<DialogueWindow>().SelectedDialogueChoice);

        screens.Get<DialogueWindow>().ConfirmDialogue();
        Assert.False(screens.Get<DialogueWindow>().IsOpen);

        runtime.Publish(ClientEvent.DialogueShown(
            2,
            Local,
            ClientContentFixture.Villager,
            default,
            node: 0,
            choices: 0));
        screens.Update();
        Assert.True(screens.Get<DialogueWindow>().IsOpen);

        screens.Get<DialogueWindow>().CancelDialogue();
        Assert.False(screens.Get<DialogueWindow>().IsOpen);
    }

    [Fact]
    public async Task Choosing_a_choice_sends_dialogue_choose_and_waits_for_the_server()
    {
        await using DialogueScreenFixture fixture = await DialogueScreenFixture.StartAsync();
        fixture.EnqueueDialogueShown(ClientContentFixture.Merchant, ClientContentFixture.MerchantDialogue, 0, 0b101);
        await fixture.WaitUntilAsync(() => fixture.Screens.Get<DialogueWindow>().IsOpen, "the dialogue never opened");
        fixture.Screens.Update();

        // A choice outside the offered mask is ignored and sends nothing.
        fixture.Screens.Get<DialogueWindow>().ChooseDialogue(1);
        Assert.DoesNotContain(fixture.Connection.Sends, frame => ModuleFrames.IsCommand<ChooseDialogue>(frame.Payload));

        // Clicking the second offered row answers definition choice 2.
        fixture.Screens.Bindings.Lists["dialogue.choices"]()[1].Activate();
        FakeClientConnection.SentFrame frame = await fixture.SingleSentAsync<ChooseDialogue>();
        var decoded = frame.Payload;
        var choose = ModuleFrames.ReadCommand<ChooseDialogue>(decoded);
        Assert.Equal(0, choose.Node);
        Assert.Equal(2, choose.Choice);
        Assert.True(fixture.Screens.Get<DialogueWindow>().DialogueWaiting);

        fixture.EnqueueDialogueClosed();
        await fixture.WaitUntilAsync(() => !fixture.Screens.Get<DialogueWindow>().IsOpen, "the dialogue never closed");
        Assert.False(fixture.Screens.Get<DialogueWindow>().DialogueWaiting);
    }

    [Fact]
    public async Task Leaving_a_conversation_sends_the_leave_choice()
    {
        await using DialogueScreenFixture fixture = await DialogueScreenFixture.StartAsync();
        fixture.EnqueueDialogueShown(ClientContentFixture.Merchant, ClientContentFixture.MerchantDialogue, 0, 0b111);
        await fixture.WaitUntilAsync(() => fixture.Screens.Get<DialogueWindow>().IsOpen, "the dialogue never opened");

        fixture.Screens.Get<DialogueWindow>().CancelDialogue();
        FakeClientConnection.SentFrame frame = await fixture.SingleSentAsync<ChooseDialogue>();
        var decoded = frame.Payload;
        var choose = ModuleFrames.ReadCommand<ChooseDialogue>(decoded);
        Assert.Equal(0, choose.Node);
        Assert.Equal(DialogueChooseCommand.Leave, choose.Choice);
        Assert.True(fixture.Screens.Get<DialogueWindow>().DialogueWaiting);
    }

    private static (ScreenList Screens, ClientRuntime Runtime) Offline()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        var player = new ClientUiLocalPlayer { Key = Local };
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            runtime,
            world,
            player,
            () => ClientContentFixture.StorySnapshot());
        return (screens, runtime);
    }

    private sealed class DialogueScreenFixture : IAsyncDisposable
    {
        private readonly LiveClientSession _session;
        private uint _sequence = 1;

        private DialogueScreenFixture(
            FakeClientConnection connection,
            LiveClientSession session,
            ScreenList screens)
        {
            Connection = connection;
            _session = session;
            Screens = screens;
        }

        public FakeClientConnection Connection { get; }

        public ScreenList Screens { get; }

        public static async Task<DialogueScreenFixture> StartAsync()
        {
            var factory = new ScriptedConnectionFactory();
            FakeClientConnection connection = factory.Enqueue();
            connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, new ServerHello(
                Guid.Parse("66666666-6666-6666-6666-666666666666"),
                30,
                30,
                ContentHash.FromUtf8("manifest"),
                0,
                (ulong)ProtocolCapabilities.Snapshots));
            var characters = new CryBits.Networking.Messages.CharacterSummary[8];
            characters[0] = new CryBits.Networking.Messages.CharacterSummary(
                Local.Value,
                "Hero",
                Guid.Parse("77777777-7777-7777-7777-777777777777"),
                1);
            for (var index = 1; index < characters.Length; index++)
            {
                characters[index] = new CryBits.Networking.Messages.CharacterSummary(
                    Guid.Empty, string.Empty, Guid.Empty, 0);
            }

            connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, new AuthResult(
                Guid.Parse("33333333-3333-3333-3333-333333333333"),
                [.. characters],
                0));
            connection.Enqueue(
                MessageIds.ContentManifest,
                MessageChannel.Control,
                new ContentManifest(
                    ClientContentFixture.Revision.Value,
                    1,
                    ContentHash.FromUtf8("manifest"),
                    HostTestKit.Zone));

            ContentSnapshot content = ClientContentFixture.StorySnapshot();
            var cache = new ContentCache();
            var active = new ActiveContent();
            var loader = new FixtureLoader(cache, content);
            var world = new ReplicaWorld();
            var runtime = new ClientRuntime(
                new ReplicaSynchronizer(world, ZoneId.Empty),
                content: () => active.Snapshot ?? content);
            var player = new ClientUiLocalPlayer();
            var session = new LiveClientSession(
                factory,
                loader,
                runtime,
                player,
                HostTestKit.OnlineOptions(),
                cache: cache,
                activeContent: active);

            Assert.True((await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken)).Succeeded);
            ClientCommandResult selected = await session.Characters.SelectCharacterAsync(
                Local.Value.ToString("D"),
                TestContext.Current.CancellationToken);
            Assert.True(selected.Succeeded, selected.Error);

            var screens = new ScreenList(session, runtime, world, player, () => active.Snapshot ?? content);
            var fixture = new DialogueScreenFixture(connection, session, screens);
            var classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
            byte[] profile = CryBits.Client.Tests.Replication.SnapshotFactory.Profile(classId, "Hero");
            byte[] components = SnapshotFactory.Set(
                (SnapshotComponentId.Position, SnapshotFactory.Position(
                    4,
                    6,
                    (4 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                    (6 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                    CryBits.Core.Math.Direction.Down)),
                (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), SnapshotFactory.Vitals(100, 50, 100, 50)),
                (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(
                    Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
                (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.PlayerProfile>(), profile),
                (SnapshotComponentId.Inventory, SnapshotFactory.Inventory([])),
                (SnapshotComponentId.Equipment, SnapshotFactory.Inventory([])));
            fixture.EnqueueSnapshot(SnapshotFactory.Encode(
                1,
                keyframe: true,
                serverTick: 100,
                spawns: [SnapshotFactory.Spawn(7, Local, CryBits.Contracts.Common.EntityKind.Player, components)],
                map: ClientContentFixture.Map));
            await fixture.WaitUntilAsync(
                () => fixture.Screens.Player is not null,
                "the local player never spawned");
            return fixture;
        }

        public void EnqueueDialogueShown(
            ContentId<NpcDefinition> speaker,
            ContentId<DialogueDefinition> dialogue,
            int node,
            int choices) =>
            Connection.Enqueue(
                MessageIds.ModuleEvent,
                MessageChannel.Control,
                ModuleFrames.Event(new DialogueShownEvent(
                    new EntityHandle(7, 1), speaker, dialogue, node, choices, new Tick(110 + _sequence))));

        public void EnqueueDialogueClosed() =>
            Connection.Enqueue(
                MessageIds.ModuleEvent,
                MessageChannel.Control,
                ModuleFrames.Event(new DialogueClosedEvent(new EntityHandle(7, 1), new Tick(120 + _sequence))));

        public async Task<FakeClientConnection.SentFrame> SingleSentAsync<T>(int skip = 0)
            where T : struct, IWireContract<T>
        {
            await WaitUntilAsync(
                () => Connection.Sends.Count(frame => ModuleFrames.IsCommand<T>(frame.Payload)) > skip,
                $"no {typeof(T).Name} command was sent");
            return Connection.Sends.Where(frame => ModuleFrames.IsCommand<T>(frame.Payload)).Skip(skip).First();
        }

        public async Task WaitUntilAsync(Func<bool> condition, string detail)
        {
            var deadline = TimeProvider.System.GetTimestamp()
                + (long)(TimeProvider.System.TimestampFrequency * 10);

            while (TimeProvider.System.GetTimestamp() < deadline)
            {
                _session.Pump();
                Screens.Update();
                if (condition())
                {
                    return;
                }

                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            throw new TimeoutException(detail);
        }

        public ValueTask DisposeAsync() => _session.DisposeAsync();

        private void EnqueueSnapshot(byte[] payload)
        {
            _sequence++;
            Connection.EnqueueRaw(ChannelKind.Snapshots, 0, MessageChannel.Snapshots, payload);
        }
    }

    private sealed class FixtureLoader : IContentSnapshotLoader
    {
        private readonly ContentCache _cache;
        private readonly ContentSnapshot _content;
        private readonly byte[] _bundle = "client-dialogue-content-fixture"u8.ToArray();

        public FixtureLoader(ContentCache cache, ContentSnapshot content)
        {
            _cache = cache;
            _content = content;
        }

        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            ContentHash hash = ContentHash.From(_bundle);
            Assert.True(_cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(_content, hash));
        }
    }
}
