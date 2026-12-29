using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Social;
using CryBits.Gameplay.Server.Tests.Systems.Ai;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Systems.Chat;

/// <summary>Verifies chat validation, sanitization, routing, and rate limiting.</summary>
public sealed class ChatSystemTests
{
    /// <summary>The server-only system channel cannot be selected by a client.</summary>
    [Fact]
    public void Client_cannot_send_the_system_channel()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.System, "hello");
        zone.Run();

        AssertRejected(zone, CommandRejectionReason.Unauthorized);
        Assert.Empty(zone.Events<ChatMessageEvent>().ToArray());
    }

    /// <summary>Control characters are stripped and whitespace runs collapse to one space.</summary>
    [Fact]
    public void Chat_text_is_sanitized()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Local, "  hello\t\tworld\u0007  ");
        zone.Run();

        var message = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal("hello world", message.Message.ToString());
        Assert.Equal(ChatChannel.Local, message.Channel);
        Assert.Equal(player, message.Sender);
        Assert.Equal(new Tick(1), message.Tick);
    }

    /// <summary>A message that contains only controls has nothing left to send.</summary>
    [Fact]
    public void Control_only_message_is_rejected()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Local, "\u0000\u0001\u0002");
        zone.Run();

        AssertRejected(zone, CommandRejectionReason.InvalidMessage);
    }

    /// <summary>One sender is limited to three accepted messages per tick.</summary>
    [Fact]
    public void Rate_limit_rejects_the_fourth_message()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Global, "one");
        zone.Send(player, 2, ChatChannel.Global, "two");
        zone.Send(player, 3, ChatChannel.Global, "three");
        zone.Send(player, 4, ChatChannel.Global, "four");
        zone.Run();

        Assert.Equal(ChatSystem.MaxMessagesPerTick, zone.Events<ChatMessageEvent>().Length);
        AssertRejected(zone, CommandRejectionReason.RateLimited);
    }

    /// <summary>A private message requires a live recipient name.</summary>
    [Fact]
    public void Private_message_resolves_its_target()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");
        var mage = zone.AddPlayer(2, "Mage");

        zone.Send(player, 1, ChatChannel.Private, "hi", "Mage");
        zone.Send(player, 2, ChatChannel.Private, "hi", "Nobody");
        zone.Run();

        var message = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.True(message.HasTarget);
        Assert.Equal(zone.World.Entities.Key(mage), message.Target);
        AssertRejected(zone, CommandRejectionReason.Custom);
    }

    /// <summary>The party and trade channels consult the routing seam when one is supplied.</summary>
    [Fact]
    public void Party_and_trade_use_the_routing_seam()
    {
        var routing = new StubRouting(allowed: false);
        var zone = new ChatZone(null, routing);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Party, "hi");
        zone.Send(player, 2, ChatChannel.Trade, "hi");
        zone.Run();

        Assert.Equal(2, zone.Events<CommandRejectedEvent>().Length);
        Assert.All(zone.Events<CommandRejectedEvent>().ToArray(), rejection =>
            Assert.Equal(CommandRejectionReason.Custom, rejection.Reason)
        );
    }

    /// <summary>Without a routing seam the party and trade channels are accepted as the W4-J seam.</summary>
    [Fact]
    public void Party_and_trade_are_accepted_without_a_routing_seam()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Party, "hi");
        zone.Send(player, 2, ChatChannel.Trade, "hi");
        zone.Run();

        Assert.Equal(2, zone.Events<ChatMessageEvent>().Length);
    }

    /// <summary>Rejected attempts do not consume the per-tick accepted-message quota.</summary>
    [Fact]
    public void Rate_limit_counts_only_accepted_messages()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.System, "rejected");
        zone.Send(player, 2, ChatChannel.System, "rejected");
        zone.Send(player, 3, ChatChannel.System, "rejected");
        zone.Send(player, 4, ChatChannel.Global, "one");
        zone.Send(player, 5, ChatChannel.Global, "two");
        zone.Send(player, 6, ChatChannel.Global, "three");
        zone.Run();

        Assert.Equal(3, zone.Events<ChatMessageEvent>().Length);
        Assert.Equal(3, zone.Events<CommandRejectedEvent>().Length);
        Assert.All(zone.Events<CommandRejectedEvent>().ToArray(), rejection =>
            Assert.Equal(CommandRejectionReason.Unauthorized, rejection.Reason)
        );
    }

    /// <summary>A non-private message carries no target.</summary>
    [Fact]
    public void Non_private_message_has_no_target()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Global, "hi", "Mage");
        zone.Run();

        var message = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.False(message.HasTarget);
        Assert.True(message.Target.IsEmpty);
    }

    /// <summary>A silenced sender is rejected before any routing or message work.</summary>
    [Fact]
    public void Muted_sender_is_rejected()
    {
        var zone = new ChatZone(new StubModeration(silenced: true), null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Global, "hi");
        zone.Run();

        AssertRejected(zone, CommandRejectionReason.Muted);
    }

    /// <summary>A dead player cannot chat.</summary>
    [Fact]
    public void Dead_player_cannot_chat()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero", hp: 0);

        zone.Send(player, 1, ChatChannel.Global, "hi");
        zone.Run();

        AssertRejected(zone, CommandRejectionReason.InvalidState);
    }

    /// <summary>A message longer than 256 UTF-8 bytes is bounded by the contract before it is emitted.</summary>
    [Fact]
    public void Long_message_is_bounded()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Global, new string('a', 300));
        zone.Run();

        var message = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal(FixedString256.Capacity, message.Message.Length);
    }

    /// <summary>Asserts the single rejection reason of the phase.</summary>
    /// <summary>"/sit" starts the sender's own animation instead of saying it; attacking ends it.</summary>
    [Fact]
    public void A_slash_and_an_own_animation_plays_it_until_the_player_attacks()
    {
        var zone = new ChatZone(null, null, emotes: true);
        var player = zone.AddPlayer(1, "Hero");
        zone.World.Add(player, new Appearance(CoreSystemTestKit.Asset, 0, 0, 0, 0));
        zone.World.Add(player, Emote.None);
        zone.World.Add(player, default(Casting));

        zone.Send(player, 1, ChatChannel.Local, "/Sit");
        zone.Send(player, 2, ChatChannel.Local, "/walk");
        zone.Send(player, 3, ChatChannel.Local, "/dance");
        zone.Run();

        Assert.Equal("sit", zone.World.Read<Emote>(player).Name.ToString());
        // Neither walking nor an animation the character lacks is a command, and neither is said aloud.
        Assert.Empty(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal(2, zone.Events<CommandRejectedEvent>().Length);

        // The commands are gone; a swing at the same tick ends it.
        zone.World.Add(player, new Shared.Combat.AttackState(default, 0, 0, LastSwingTick: 1));
        zone.Run();

        Assert.True(zone.World.Read<Emote>(player).Name.IsEmpty);
    }

    /// <summary>A whisper finds its recipient however the name is capitalised.</summary>
    [Fact]
    public void Slash_w_whispers_to_a_player()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");
        var mage = zone.AddPlayer(2, "Mage");

        zone.Send(player, 1, ChatChannel.Local, "/w mage over here");
        zone.Run();

        var message = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal(ChatChannel.Private, message.Channel);
        Assert.Equal(zone.World.Entities.Key(mage), message.Target);
        Assert.Equal("over here", message.Message.ToString());
        Assert.Equal("Mage", message.ToName.ToString());
    }

    /// <summary>A command word writes to its channel.</summary>
    [Fact]
    public void A_command_word_picks_its_channel()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Local, "/g to everyone");
        zone.Run();

        var message = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal(ChatChannel.Global, message.Channel);
        Assert.Equal("g", message.Command.ToString());
        Assert.Equal("to everyone", message.Message.ToString());
    }

    /// <summary>The same words a third time, and web addresses, are refused; shouting is calmed.</summary>
    [Fact]
    public void Repeats_and_web_addresses_are_refused_and_capitals_calmed()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");

        zone.Send(player, 1, ChatChannel.Local, "BUY MY THINGS NOW");
        zone.Send(player, 2, ChatChannel.Local, "see www.example.com");
        zone.Run();

        Assert.Equal("buy my things now", Assert.Single(zone.Events<ChatMessageEvent>().ToArray()).Message.ToString());
        AssertRejected(zone, CommandRejectionReason.Custom);

        for (uint sequence = 3; sequence < 6; sequence++)
        {
            zone.Send(player, sequence, ChatChannel.Local, "hello");
        }

        zone.Run();

        Assert.Equal(2, zone.Events<ChatMessageEvent>().Length);
        AssertRejected(zone, CommandRejectionReason.Custom);
    }

    /// <summary>A mistyped command, and a whisper with no words, never reach the others.</summary>
    [Theory]
    [InlineData("/zzz hi", "ui.chat.refused.unknown_command")]
    [InlineData("/ww mage secret", "ui.chat.refused.unknown_command")]
    [InlineData("/r", "ui.chat.refused.unknown_command")]
    [InlineData("/ hi", "ui.chat.refused.unknown_command")]
    [InlineData("/w", "ui.chat.refused.empty_whisper")]
    [InlineData("/w mage", "ui.chat.refused.empty_whisper")]
    [InlineData("/w nobody secret", "ui.chat.refused.offline")]
    [InlineData("see spam.example", "ui.chat.refused.web_address")]
    [InlineData("go to Cheap-Gold.com/now", "ui.chat.refused.web_address")]
    public void A_line_that_must_not_be_said_is_refused(string line, string text)
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");
        zone.AddPlayer(2, "Mage");

        zone.Send(player, 1, ChatChannel.Local, line);
        zone.Run();

        Assert.Empty(zone.Events<ChatMessageEvent>().ToArray());
        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(RefusalText.From(text), rejection.Text);
    }

    /// <summary>A repeat is counted per reader, whatever the capitals, and is forgotten after a while.</summary>
    [Fact]
    public void A_repeat_is_per_reader_and_expires()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");
        zone.AddPlayer(2, "Mage");

        zone.Send(player, 1, ChatChannel.Local, "gg");
        zone.Send(player, 2, ChatChannel.Local, "GG");
        zone.Send(player, 3, ChatChannel.Local, "/w mage gg");
        zone.Run();

        Assert.Equal(3, zone.Events<ChatMessageEvent>().Length);

        zone.Send(player, 4, ChatChannel.Local, "Gg");
        zone.Run();

        AssertRejected(zone, CommandRejectionReason.Custom);

        zone.Send(player, 5, ChatChannel.Local, "gg");
        zone.Run(1 + (30 * ChatSystem.RepeatSeconds));

        Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
    }

    /// <summary>A line that a link would push over the limit is refused whole.</summary>
    [Fact]
    public void A_line_too_long_with_its_link_is_refused_whole()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");
        zone.World.Add(
            player,
            InventoryState.Empty.WithSlot(3, new ItemStack(new ContentId<ItemDefinition>(Guid.NewGuid()), 1))
        );

        zone.Send(
            player,
            1,
            ChatChannel.Local,
            new string('a', 230)
                + /*lang=json*/
                " {bag:3}"
        );
        zone.Run();

        Assert.Empty(zone.Events<ChatMessageEvent>().ToArray());
        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(RefusalText.From("ui.chat.refused.too_long"), rejection.Text);
    }

    /// <summary>A link is made only to what the writer holds, and cannot be typed.</summary>
    [Fact]
    public void Item_links_come_from_the_writers_bag()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero");
        var item = Guid.Parse("11111111-2222-4333-8444-555555555555");
        zone.World.Add(player, InventoryState.Empty.WithSlot(3, new ItemStack(new ContentId<ItemDefinition>(item), 1)));

        zone.Send(player, 1, ChatChannel.Local, "{bag:3} {bag:4} " + ChatText.ItemLink(item));
        zone.Run();

        Assert.Equal(
            ChatText.ItemLink(item) + " {bag:4} {item " + item.ToString("N") + "}",
            Assert.Single(zone.Events<ChatMessageEvent>().ToArray()).Message.ToString()
        );
    }

    /// <summary>A staff mark is joined before the chat name without splitting a UTF-8 sequence.</summary>
    [Fact]
    public void Staff_mark_precedes_the_chat_name()
    {
        var zone = new ChatZone(null, null);
        var player = zone.AddPlayer(1, "Hero", mark: "[GM]");

        zone.Send(player, 1, ChatChannel.Global, "hi");
        zone.Run();

        var message = Assert.Single(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal("[GM] Hero", message.FromName.ToString());
    }

    private static void AssertRejected(ChatZone zone, CommandRejectionReason reason)
    {
        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(reason, rejection.Reason);
    }

    /// <summary>A moderation stub that answers with a fixed value.</summary>
    private sealed class StubModeration : IChatModerationQuery
    {
        private readonly bool _silenced;

        internal StubModeration(bool silenced)
        {
            _silenced = silenced;
        }

        public bool IsSilenced(EntityKey sender) => _silenced;
    }

    /// <summary>A routing stub that answers with a fixed value.</summary>
    private sealed class StubRouting : IChatRoutingQuery
    {
        private readonly bool _allowed;

        internal StubRouting(bool allowed)
        {
            _allowed = allowed;
        }

        public bool CanRoute(EntityKey sender, ChatChannel channel) => _allowed;
    }
}

/// <summary>One chat zone: a world, buffers, and the single chat system.</summary>
internal sealed class ChatZone
{
    /// <summary>Creates the fixture.</summary>
    /// <param name="moderation">The moderation seam, or <see langword="null"/>.</param>
    /// <param name="routing">The routing seam, or <see langword="null"/>.</param>
    /// <param name="emotes">Whether the picture can sit and gestures and profiles run.</param>
    /// <param name="definitions">The definitions, or <see langword="null"/> for the usual ones.</param>
    internal ChatZone(
        IChatModerationQuery? moderation,
        IChatRoutingQuery? routing,
        bool emotes = false,
        DefinitionSet? definitions = null
    )
    {
        var content = emotes ? WithSitting(AiTestKit.NewContent()) : AiTestKit.NewContent();
        Content = definitions is null
            ? content
            : new ContentSnapshot(
                content.Revision,
                content.SchemaVersion,
                definitions,
                content.Maps,
                content.Assets,
                content.Rules,
                content.Localization
            );
        World = AiTestKit.NewWorld();
        Spatial = new ZoneSpatialIndex();
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(AiTestKit.WorldSeed, AiTestKit.Zone);

        var descriptor = SystemDescriptor.FromInstance(new ChatSystem(moderation, routing));
        SystemDescriptor[] descriptors =
        [
            SystemDescriptor.FromInstance(new MovementSystem()),
            SystemDescriptor.FromInstance(new CombatSystem()),
            SystemDescriptor.FromInstance(new VitalsRegenSystem()),
            SystemDescriptor.FromInstance(new InventorySystem()),
            SystemDescriptor.FromInstance(new EquipmentSystem()),
            descriptor,
            .. emotes
                ?
                [
                    SystemDescriptor.FromInstance(new EmoteSystem()),
                    SystemDescriptor.FromInstance(new ProfileSystem(moderation)),
                ]
                : Array.Empty<SystemDescriptor>(),
        ];

        Graph = SystemGraph.Build(World.Components, descriptors, Boundary);
    }

    /// <summary>The pinned content snapshot.</summary>
    internal ContentSnapshot Content { get; }

    /// <summary>The world the system reads.</summary>
    internal World World { get; }

    /// <summary>The zone spatial index.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>The phase boundary that owns the buffers.</summary>
    internal BuffersPhaseBoundary Boundary { get; }

    /// <summary>The deterministic random streams.</summary>
    internal ZoneRandomStreams Random { get; }

    /// <summary>The validated scheduler graph.</summary>
    internal SystemGraph Graph { get; }

    private static ContentSnapshot WithSitting(ContentSnapshot content) =>
        new(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            content.Maps,
            new AssetCatalog([
                new AssetDescriptor(
                    CoreSystemTestKit.Asset,
                    AssetKind.SpriteSheet,
                    ContentHash.FromUtf8("sitter"),
                    16,
                    16,
                    0,
                    0,
                    0,
                    [new AnimationFrame(0, 0, 16, 16, 6)],
                    new SpriteSheetDefinition(
                        SpriteSheetDirections.One,
                        [
                            new SpriteSheetAnimation("idle", [0], loop: true),
                            new SpriteSheetAnimation("sit", [0], loop: true),
                        ]
                    )
                ),
            ]),
            content.Rules,
            content.Localization
        );

    /// <summary>Adds a player with a durable name.</summary>
    internal EntityHandle AddPlayer(int key, string name, int hp = 100, string mark = "")
    {
        var handle = World.Create(AiTestKit.Key(key));
        var tile = new TilePosition(key, 2);
        var position = new Position(AiTestKit.Map, tile.ToWorldCenter(), Direction.Down);

        World.Add(handle, position);
        World.Add(handle, new VitalPools(hp, 0, 100, 0));
        World.Add(
            handle,
            new PlayerProfile(FixedString64.From(name), CoreSystemTestKit.ClassId, 0, FixedString64.From(mark))
        );
        World.Add(handle, AiTestKit.IdleMovement(1024));
        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Queues one chat command.</summary>
    internal void Send(EntityHandle player, uint sequence, ChatChannel channel, string message, string target = "")
    {
        Boundary.Commands.Add(new PlayerCommand<SendChat>(player, sequence, new SendChat(channel, message, target)));
    }

    /// <summary>Runs the simulation phase at tick one.</summary>
    internal void Run(long tick = 1)
    {
        Boundary.Events.Clear();
        var context = new SystemContext(
            World,
            Content,
            new TickContext(new Tick(tick), new TickRate(30), CoreSystemTestKit.Revision, CoreSystemTestKit.WorldSeed),
            Spatial,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural
        );

        Graph.ExecutePhase(SystemPhase.Simulation, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Reads the events the last completed phase emitted.</summary>
    internal ReadOnlySpan<T> Events<T>()
        where T : struct => Boundary.Events.Read<T>();
}
