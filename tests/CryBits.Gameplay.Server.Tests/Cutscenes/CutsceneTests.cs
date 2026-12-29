using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Maps;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Tests.Dialogues;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Cutscenes;

public sealed class CutsceneTests
{
    private static readonly ContentId<EventDefinition> Lair = new(Guid.Parse("e0000000-0000-4000-8000-0000000000c1"));
    private static readonly ContentId<CutsceneDefinition> Intro = new(
        Guid.Parse("c5ce0000-0000-4000-8000-0000000000c1")
    );
    private static readonly TilePosition Start = new(3, 4);
    private static readonly TilePosition End = new(6, 6);

    [Fact]
    public void A_party_watches_together_protected_and_ends_in_the_same_place_before_the_event_goes_on()
    {
        var game = new Game(Scene(CutsceneAudience.Party));
        var first = game.Join(1);
        var second = game.Join(2);
        game.Party(first, second);

        game.Use(first);

        Assert.All([first, second], player => Assert.True(game.Watch(player).IsWatching));
        Assert.True(
            StatusRules.HasRestriction(game.Zone.Content, game.Zone.World, second, StatusRestriction.Invulnerable)
        );
        Assert.True(
            StatusRules.HasRestriction(game.Zone.Content, game.Zone.World, second, StatusRestriction.CannotMove)
        );
        game.Run(30);
        Assert.False(game.Titled(first));

        game.Run(40);

        Assert.All([first, second], player => Assert.False(game.Watch(player).IsWatching));
        Assert.All([first, second], player => Assert.Equal(End.ToWorldCenter(), game.Position(player)));
        Assert.False(
            StatusRules.HasRestriction(game.Zone.Content, game.Zone.World, second, StatusRestriction.Invulnerable)
        );
        game.Run(2);
        Assert.True(game.Titled(first));
    }

    [Fact]
    public void Skipping_leaves_a_player_where_watching_would_and_the_event_waits_for_the_others()
    {
        var game = new Game(Scene(CutsceneAudience.Party));
        var first = game.Join(1);
        var second = game.Join(2);
        game.Party(first, second);
        game.Use(first);

        game.Skip(first);
        game.Run(2);

        Assert.False(game.Watch(first).IsWatching);
        Assert.Equal(End.ToWorldCenter(), game.Position(first));
        Assert.True(game.Watch(second).IsWatching);
        Assert.False(game.Titled(first));

        game.Skip(second);
        game.Run(2);

        Assert.Equal(End.ToWorldCenter(), game.Position(second));
        Assert.True(game.Titled(first));
    }

    [Fact]
    public void A_scene_for_one_player_leaves_the_party_alone()
    {
        var game = new Game(Scene(CutsceneAudience.Player));
        var first = game.Join(1);
        var second = game.Join(2);
        game.Party(first, second);

        game.Use(first);

        Assert.True(game.Watch(first).IsWatching);
        Assert.False(game.Watch(second).IsWatching);
    }

    [Fact]
    public void A_scene_that_cannot_be_skipped_stays()
    {
        var game = new Game(Scene(CutsceneAudience.Player) with { Unskippable = true });
        var player = game.Join(1);
        game.Use(player);

        game.Skip(player);

        Assert.True(game.Watch(player).IsWatching);
    }

    [Fact]
    public void An_end_tile_in_a_wall_or_outside_the_map_leaves_the_player_where_they_stood()
    {
        var game = new Game(Scene(CutsceneAudience.Player) with { EndsAt = new TilePosition(-4, 900) });
        var player = game.Join(1);
        var from = game.Position(player);
        game.Use(player);

        game.Run(70);

        Assert.False(game.Watch(player).IsWatching);
        Assert.Equal(from, game.Position(player));
    }

    [Fact]
    public void A_party_member_away_from_the_scene_is_left_where_they_are()
    {
        var game = new Game(Scene(CutsceneAudience.Party));
        var first = game.Join(1);
        var far = game.Join(2);
        game.Party(first, far);
        game.Zone.MoveTo(far, new TilePosition(Start.X + CutsceneStarter.GatherTiles + 1, Start.Y));
        var from = game.Position(far);

        game.Use(first);
        game.Run(70);

        Assert.Equal(from, game.Position(far));
        Assert.False(StatusRules.HasRestriction(game.Zone.Content, game.Zone.World, far, StatusRestriction.CannotMove));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_character_watches_a_scene_once_unless_the_event_plays_it_every_time(bool everyTime)
    {
        var game = new Game(Scene(CutsceneAudience.Player), everyTime);
        var player = game.Join(1);
        game.Use(player);
        game.Run(80);
        game.Zone.MoveTo(player, Start);
        game.Run(8);

        game.Use(player);

        Assert.Equal(everyTime, game.Watch(player).IsWatching);
    }

    [Fact]
    public void Whoever_was_after_a_watcher_leaves_them_alone_and_goes_home()
    {
        var game = new Game(Scene(CutsceneAudience.Player));
        var player = game.Join(1);
        var hunter = game.Zone.AddNpc(9, new TilePosition(3, 6), game.Aggressive);
        game.Zone.World.Add(hunter, default(NpcMind));
        game.Look();
        Assert.Equal(player, game.Zone.World.Read<Aggro>(hunter).Target);

        game.Use(player);
        game.Look();

        Assert.False(game.Zone.World.Read<Aggro>(hunter).HasTarget);
        Assert.True(game.Zone.World.Read<NpcMind>(hunter).Returning);
    }

    [Fact]
    public void Whoever_leaves_in_the_middle_comes_back_where_the_scene_ends()
    {
        var game = new Game(Scene(CutsceneAudience.Player));
        var player = game.Join(1);
        game.Use(player);

        // What a fresh entity of a character who left looks like: not watching, its variables kept.
        using (var write = game.Zone.World.Write<CutsceneWatch>(player))
        {
            write.Value = default;
        }

        game.Run(2);

        Assert.Equal(End.ToWorldCenter(), game.Position(player));
    }

    [Fact]
    public void Skipping_by_vote_takes_more_than_half_and_then_ends_it_for_all()
    {
        var game = new Game(Scene(CutsceneAudience.Party) with { SkipByVote = true });
        var first = game.Join(1);
        var second = game.Join(2);
        game.Party(first, second);
        game.Use(first);

        game.Skip(first);
        game.Run(2);

        Assert.All([first, second], player => Assert.True(game.Watch(player).IsWatching));
        Assert.Equal((1, 2), (game.Watch(second).Votes, game.Watch(second).Voters));

        game.Skip(second);
        game.Run(2);

        Assert.All([first, second], player => Assert.False(game.Watch(player).IsWatching));
        Assert.All([first, second], player => Assert.Equal(End.ToWorldCenter(), game.Position(player)));
    }

    [Fact]
    public void A_scene_that_ends_when_hit_leaves_its_watcher_open_to_blows()
    {
        var game = new Game(Scene(CutsceneAudience.Player) with { EndsWhenHit = true });
        var player = game.Join(1);
        var from = game.Position(player);
        game.Use(player);

        Assert.False(
            StatusRules.HasRestriction(game.Zone.Content, game.Zone.World, player, StatusRestriction.Invulnerable)
        );
        Assert.True(
            StatusRules.HasRestriction(game.Zone.Content, game.Zone.World, player, StatusRestriction.CannotMove)
        );

        var vitals = game.Zone.World.Read<VitalPools>(player);
        using (var write = game.Zone.World.Write<VitalPools>(player))
        {
            write.Value = vitals with { Hp = vitals.Hp - 1 };
        }

        game.Run(1);

        Assert.False(game.Watch(player).IsWatching);
        Assert.Equal(from, game.Position(player));
    }

    private static CutsceneDefinition Scene(CutsceneAudience audience) =>
        new()
        {
            Id = Intro,
            Name = new("cutscene.name"),
            Audience = audience,
            EndsAt = End,
            Steps = [new FadeStep { Duration = 60, Out = true }],
        };

    private sealed class Game
    {
        private long _tick;

        public Game(CutsceneDefinition scene, bool everyTime = false)
        {
            var content = DialogueQuestTestKit.NewContent();
            var map = content.Maps.Items.Single(one => one.Definition.Id == CoreSystemTestKit.Map);
            var events = new DefinitionCatalog<EventDefinition>([
                new EventDefinition
                {
                    Id = Lair,
                    Name = new("event.name"),
                    Pages =
                    [
                        new EventPage
                        {
                            Commands = [new CutsceneCommand(Intro, everyTime), new TitleCommand(new("event.title"))],
                        },
                    ],
                },
            ]);
            Zone = new DialogueQuestZone(
                new ContentSnapshot(
                    content.Revision,
                    content.SchemaVersion,
                    content.Definitions.With(new DefinitionCatalog<CutsceneDefinition>([scene])) with
                    {
                        Events = events,
                        Npcs = new DefinitionCatalog<NpcDefinition>([
                            .. content.Definitions.Npcs.Items.Select(npc =>
                                npc.Id == DialogueQuestTestKit.Plain
                                    ? npc with
                                    {
                                        Behavior = NpcBehavior.Aggressive,
                                        AggroRangeTiles = 5,
                                    }
                                    : npc
                            ),
                        ]),
                    },
                    new MapCatalog([
                        new MapContent(
                            map.Definition with
                            {
                                Events =
                                [
                                    new EventPlacement(
                                        Guid.Parse("e1000000-0000-4000-8000-0000000000c1"),
                                        Lair,
                                        new TilePosition(3, 3)
                                    ),
                                ],
                            },
                            map.Chunks
                        ),
                    ]),
                    content.Assets,
                    content.Rules,
                    content.Localization
                )
            );
        }

        public DialogueQuestZone Zone { get; }

        public ContentId<NpcDefinition> Aggressive { get; } = DialogueQuestTestKit.Plain;

        // The shared zone leaves this system out: it has no place in its order.
        public void Look()
        {
            var context = Zone.SystemContext(++_tick);
            new AggroSystem().Execute(in context);
        }

        public EntityHandle Join(int key)
        {
            var player = Zone.AddPlayer(key, Start);
            Run(8);
            return player;
        }

        public void Party(EntityHandle leader, EntityHandle member)
        {
            var first = Zone.World.Entities.Key(leader);
            var second = Zone.World.Entities.Key(member);
            Assert.True(Zone.Parties.TryInvite(default, first, second, out _));
            Assert.True(Zone.Parties.TryAccept(default, first, second, out _));
        }

        public void Run(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                Zone.RunPhase(SystemPhase.Simulation, ++_tick);
            }
        }

        public void Use(EntityHandle player)
        {
            Zone.Face(player, new TilePosition(3, 3));
            Zone.AddCommand(new PlayerCommand<UseEvent>(player, 1, new UseEvent(0)));
            Run(1);
        }

        public void Skip(EntityHandle player)
        {
            Zone.AddCommand(new PlayerCommand<SkipCutscene>(player, 2, default));
            Run(1);
        }

        public CutsceneWatch Watch(EntityHandle player) => Zone.World.Read<CutsceneWatch>(player);

        // The command after the scene ran.
        public bool Titled(EntityHandle player) =>
            Zone.World.Read<Shared.Characters.NameStyle>(player).Title.Length > 0;

        public WorldPosition Position(EntityHandle entity) => Zone.World.Read<Position>(entity).World;
    }
}
