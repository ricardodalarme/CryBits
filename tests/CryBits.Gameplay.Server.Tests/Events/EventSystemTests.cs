using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Tests.Dialogues;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Events;

public sealed class EventSystemTests
{
    private const int Chest = 0;
    private const int Gate = 1;
    private const int Lever = 2;
    private const int Shared = 3;
    private const int Halves = 4;
    private const int Counter = 5;
    private const int Door = 6;

    private static readonly MapId Elsewhere = new(Guid.Parse("a0000000-0000-4000-8000-00000000000e"));

    private static readonly ContentId<EventDefinition> ChestEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000001")
    );
    private static readonly ContentId<EventDefinition> GateEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000002")
    );
    private static readonly ContentId<EventDefinition> LeverEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000003")
    );
    private static readonly ContentId<EventDefinition> SharedEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000004")
    );
    private static readonly ContentId<EventDefinition> CounterEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000006")
    );
    private static readonly ContentId<EventDefinition> WelcomeEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000007")
    );
    private static readonly ContentId<EventDefinition> GiftEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000008")
    );
    private static readonly ContentId<EventDefinition> DoorEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000009")
    );
    private static readonly ContentId<EventDefinition> HalvesEvent = new(
        Guid.Parse("e0000000-0000-4000-8000-000000000005")
    );

    [Fact]
    public void A_chest_pays_each_player_once_and_shows_each_of_them_their_own_page()
    {
        var game = new Game();
        var first = game.Join(1);
        var second = game.Join(2);

        game.PlayThrough(first);

        Assert.Equal(10, game.Gold(first));
        Assert.Equal(1, game.Page(first, Chest));
        Assert.Equal(0, game.Page(second, Chest));

        game.PlayThrough(first);
        game.PlayThrough(second);

        Assert.Equal(10, game.Gold(first));
        Assert.Equal(10, game.Gold(second));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Losing_the_connection_at_any_step_still_pays_exactly_once(int actions)
    {
        var game = new Game();
        var player = game.Join(1);
        for (var action = 0; action < actions; action++)
        {
            game.PlayOneAction(player);
        }

        player = game.Relog(1, player);
        game.PlayThrough(player);

        Assert.Equal(10, game.Gold(player));
        Assert.Equal(1, game.Page(player, Chest));
    }

    [Fact]
    public void A_chest_that_cannot_fit_its_reward_gives_nothing_and_can_be_used_again()
    {
        var game = new Game();
        var player = game.Join(1, DialogueQuestTestKit.FullExcept());

        game.PlayThrough(player);

        Assert.Equal(0, game.Gold(player));
        Assert.Equal(0, game.Page(player, Chest));

        game.SetInventory(player, InventoryState.Empty);
        game.PlayThrough(player);

        Assert.Equal(10, game.Gold(player));
    }

    [Fact]
    public void A_lever_opens_the_gate_for_everyone()
    {
        var game = new Game();
        var first = game.Join(1);
        var second = game.Join(2);

        game.Use(first, Lever);
        game.Run(8);

        Assert.Equal(1, game.Page(first, Gate));
        Assert.Equal(1, game.Page(second, Gate));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 6)]
    public void A_shared_reward_is_paid_once_however_soon_the_second_player_asks(bool oneAtATime, int ticksLater)
    {
        var game = new Game(oneAtATime);
        var first = game.Join(1);
        var second = game.Join(2);

        game.Face(first, Shared);
        game.World.AddCommand(new PlayerCommand<UseEvent>(first, 1, new UseEvent(Shared)));
        if (ticksLater > 0)
        {
            game.Run(ticksLater);
        }

        game.Face(second, Shared);
        game.World.AddCommand(new PlayerCommand<UseEvent>(second, 1, new UseEvent(Shared)));
        game.Run(12);

        Assert.Equal(10, game.Gold(first) + game.Gold(second));
    }

    [Fact]
    public void A_shared_reward_taken_while_a_player_was_away_is_not_paid_again_when_they_answer()
    {
        var game = new Game(sayFirst: true);
        var first = game.Join(1);
        game.Use(first, Shared);
        first = game.Relog(1, first);

        var second = game.Join(2);
        game.Use(second, Shared);
        game.Answer(second, 0, AnswerEvent.Continue);
        game.Run(8);

        game.Answer(first, 0, AnswerEvent.Continue);
        game.Run(8);

        Assert.Equal(10, game.Gold(second));
        Assert.Equal(0, game.Gold(first));
        Assert.False(game.World.World.Read<EventViews>(first).Prompt.IsOpen);
    }

    [Fact]
    public void A_reward_stopped_halfway_can_be_finished_when_the_next_page_has_nothing_to_run()
    {
        var game = new Game();
        var player = game.Join(1, DialogueQuestTestKit.FullExcept((DialogueQuestTestKit.Gold, 1)));
        game.Use(player, Halves);
        game.Run(12);
        Assert.Equal(11, game.Gold(player));
        Assert.Equal(0, game.Count(player, DialogueQuestTestKit.Blade));

        game.SetInventory(player, InventoryState.Empty);
        game.Use(player, Halves);
        game.Run(12);

        Assert.Equal(1, game.Count(player, DialogueQuestTestKit.Blade));
        Assert.Equal(0, game.Gold(player));
        Assert.Equal(1, game.Page(player, Halves));
    }

    [Fact]
    public void A_shared_gift_is_given_on_first_arrival_only()
    {
        var game = new Game(welcome: true);
        var player = game.Join(1);

        game.Run(12);
        Assert.Equal(7, game.Gold(player));
        game.Answer(player, game.World.World.Read<EventViews>(player).Prompt.Step, AnswerEvent.Continue);
        game.Run(8);

        player = game.Relog(1, player);
        game.Run(35);

        Assert.Equal(7, game.Gold(player));
        Assert.False(game.World.World.Read<EventViews>(player).Prompt.IsOpen);
    }

    [Fact]
    public void Arriving_by_the_teleport_of_an_event_starts_the_events_waiting_there()
    {
        var game = new Game(door: true);
        var player = game.Join(1);

        game.Use(player, Door);
        game.Run(12);

        Assert.Equal(Elsewhere, game.World.World.Read<Position>(player).Map);
        Assert.Equal(7, game.Gold(player));
    }

    [Fact]
    public void A_repeat_runs_until_its_break()
    {
        var game = new Game();
        var player = game.Join(1);

        game.Use(player, Counter);
        game.Run(12);

        Assert.Equal(3, game.Gold(player));
    }

    [Fact]
    public void A_chest_behind_the_player_cannot_be_used()
    {
        var game = new Game(oneAtATime: false);
        var player = game.Join(1);
        using (var write = game.World.World.Write<Position>(player))
        {
            write.Value = write.Value with { Facing = Direction.Down };
        }

        game.World.AddCommand(new PlayerCommand<UseEvent>(player, 1, new UseEvent(Chest)));

        Assert.Equal(CommandRejectionReason.OutOfRangeTarget, game.Run(1));
        Assert.Equal(0, game.Gold(player));
    }

    [Fact]
    public void Events_out_of_reach_unknown_or_answered_out_of_turn_are_refused()
    {
        var game = new Game();
        var player = game.Join(1);

        game.World.MoveTo(player, new TilePosition(7, 7));
        Assert.Equal(CommandRejectionReason.OutOfRangeTarget, game.Use(player, Chest));
        Assert.Equal(CommandRejectionReason.UnknownTarget, game.Use(player, 40));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Answer(player, 0, AnswerEvent.Continue));

        game.World.MoveTo(player, new TilePosition(3, 4));
        Assert.Null(game.Use(player, Chest));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Answer(player, 3, AnswerEvent.Continue));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Answer(player, 0, 0));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Use(player, Lever));
        Assert.Equal(0, game.Gold(player));
    }

    private sealed class Game
    {
        private long _tick;

        public Game(bool oneAtATime = false, bool sayFirst = false, bool welcome = false, bool door = false)
        {
            World = new DialogueQuestZone(Content(oneAtATime, sayFirst, welcome, door));
        }

        public DialogueQuestZone World { get; }

        public EntityHandle Join(int key, InventoryState? inventory = null)
        {
            var player = World.AddPlayer(key, new TilePosition(3, 4), inventory);
            Run(35);
            return player;
        }

        // What a relog keeps: the bag and the variables. Everything else is made again.
        public EntityHandle Relog(int key, EntityHandle player)
        {
            var durable = World.World.Entities.Key(player);
            var inventory = World.World.Read<InventoryState>(player);
            var saved = World.Variables.CaptureCharacterSection(durable);
            World.Spatial.Remove(player);
            World.World.Destroy(player);
            World.Variables.ClearOwner(VariableScope.Character, durable.Value);
            Run(1);
            if (saved is not null)
            {
                Assert.True(World.Variables.TryRestoreCharacterSection(durable, saved.Data));
            }

            return Join(key, inventory);
        }

        public CommandRejectionReason? Run(int ticks)
        {
            CommandRejectionReason? refused = null;
            for (var i = 0; i < ticks; i++)
            {
                World.RunPhase(SystemPhase.Simulation, ++_tick);
                foreach (ref readonly var rejected in World.Events<CommandRejectedEvent>())
                {
                    refused = rejected.Reason;
                }
            }

            return refused;
        }

        public void Face(EntityHandle player, int placement)
        {
            var map = World.Content.Maps.Items.Single(one =>
                one.Definition.Id == World.World.Read<Position>(player).Map
            );
            if (placement < map.Definition.Events.Length)
            {
                World.Face(player, map.Definition.Events[placement].Position);
            }
        }

        public CommandRejectionReason? Use(EntityHandle player, int placement)
        {
            Face(player, placement);
            World.AddCommand(new PlayerCommand<UseEvent>(player, 1, new UseEvent(placement)));
            return Run(1);
        }

        public CommandRejectionReason? Answer(EntityHandle player, int step, int choice)
        {
            World.AddCommand(new PlayerCommand<AnswerEvent>(player, 1, new AnswerEvent(step, choice)));
            return Run(1);
        }

        // One thing a player does: answers what is asked, or opens the chest.
        public void PlayOneAction(EntityHandle player)
        {
            var prompt = World.World.Read<EventViews>(player).Prompt;
            if (prompt.IsOpen)
            {
                Answer(player, prompt.Step, prompt.Choices == 0 ? AnswerEvent.Continue : 0);
            }
            else
            {
                Use(player, Chest);
            }

            Run(8);
        }

        // Uses the chest once and answers until it has nothing more to ask.
        public void PlayThrough(EntityHandle player)
        {
            PlayOneAction(player);
            for (var action = 0; action < 6 && World.World.Read<EventViews>(player).Prompt.IsOpen; action++)
            {
                PlayOneAction(player);
            }
        }

        public int Gold(EntityHandle player) => DialogueQuestTestKit.Quantity(World, player, DialogueQuestTestKit.Gold);

        public int Count(EntityHandle player, ContentId<ItemDefinition> item) =>
            DialogueQuestTestKit.Quantity(World, player, item);

        public int Page(EntityHandle player, int placement) => World.World.Read<EventViews>(player).PageOf(placement);

        public void SetInventory(EntityHandle player, InventoryState inventory)
        {
            using var write = World.World.Write<InventoryState>(player);
            write.Value = inventory;
        }

        private static ContentSnapshot Content(bool oneAtATime, bool sayFirst, bool welcome, bool door)
        {
            var content = DialogueQuestTestKit.NewContent();
            var map = content.Maps.Items.Single(one => one.Definition.Id == CoreSystemTestKit.Map);
            map = new MapContent(
                map.Definition with
                {
                    Events =
                    [
                        new EventPlacement(Placement(1), ChestEvent, new TilePosition(3, 3)),
                        new EventPlacement(Placement(2), GateEvent, new TilePosition(6, 6)),
                        new EventPlacement(Placement(3), LeverEvent, new TilePosition(2, 4)),
                        new EventPlacement(Placement(4), SharedEvent, new TilePosition(4, 4)),
                        new EventPlacement(Placement(5), HalvesEvent, new TilePosition(3, 5)),
                        new EventPlacement(Placement(6), CounterEvent, new TilePosition(2, 3)),
                        .. welcome
                            ? [new EventPlacement(Placement(7), WelcomeEvent, new TilePosition(9, 9))]
                            : Array.Empty<EventPlacement>(),
                        .. door
                            ? [new EventPlacement(Placement(8), DoorEvent, new TilePosition(4, 3))]
                            : Array.Empty<EventPlacement>(),
                    ],
                },
                map.Chunks
            );

            var opened = new VariableCondition("self.opened");
            var pulled = new VariableCondition("gate", VariableScope.World);
            var events = new DefinitionCatalog<EventDefinition>([
                Event(
                    ChestEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new SayCommand(new("event.open")),
                            new EffectsCommand([
                                new GiveItemEffect(DialogueQuestTestKit.Gold, 10),
                                new SetVariableEffect("self.opened", VariableScope.Character, VariableOperation.Set, 1),
                            ]),
                            new SayCommand(new("event.found")),
                            new WaitCommand(2),
                            new ChoicesCommand(new("event.more"), [new EventChoice(new("event.yes"), [], [])]),
                        ],
                    },
                    new EventPage { Conditions = [opened], Commands = [new SayCommand(new("event.empty"))] }
                ),
                Event(GateEvent, new EventPage(), new EventPage { Conditions = [pulled] }),
                Event(
                    LeverEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new EffectsCommand([
                                new SetVariableEffect("gate", VariableScope.World, VariableOperation.Set, 1),
                            ]),
                        ],
                    }
                ),
                SharedReward(oneAtATime, sayFirst),
                Event(
                    DoorEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new EffectsCommand([new WarpEffect(Elsewhere, new TilePosition(3, 4))]),
                            new WaitCommand(3),
                        ],
                    }
                ),
                Event(
                    GiftEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new EffectsCommand([
                                new GiveItemEffect(DialogueQuestTestKit.Gold, 7),
                                new SetVariableEffect(
                                    "self.welcomed",
                                    VariableScope.Character,
                                    VariableOperation.Set,
                                    1
                                ),
                            ]),
                            new SayCommand(new("event.open")),
                        ],
                    }
                ),
                Event(
                    WelcomeEvent,
                    new EventPage { Trigger = EventTrigger.Arrive, Commands = [new CallCommand(GiftEvent)] },
                    new EventPage { Conditions = [new VariableCondition("self.welcomed")] }
                ),
                Event(
                    CounterEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new RepeatCommand([
                                new EffectsCommand([
                                    new GiveItemEffect(DialogueQuestTestKit.Gold, 1),
                                    new SetVariableEffect(
                                        "self.count",
                                        VariableScope.Character,
                                        VariableOperation.Add,
                                        1
                                    ),
                                ]),
                                new IfCommand(
                                    [new VariableCondition("self.count", Value: 3)],
                                    [new BreakCommand()],
                                    []
                                ),
                            ]),
                        ],
                    }
                ),
                Event(
                    HalvesEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new EffectsCommand([
                                new GiveItemEffect(DialogueQuestTestKit.Gold, 10),
                                new SetVariableEffect("self.begun", VariableScope.Character, VariableOperation.Set, 1),
                            ]),
                            new EffectsCommand([new GiveItemEffect(DialogueQuestTestKit.Blade, 1)]),
                        ],
                    },
                    new EventPage { Conditions = [new VariableCondition("self.begun")] }
                ),
            ]);

            return new ContentSnapshot(
                content.Revision,
                content.SchemaVersion,
                content.Definitions with
                {
                    Events = events,
                },
                new MapCatalog(
                    door
                        ?
                        [
                            map,
                            new MapContent(
                                map.Definition with
                                {
                                    Id = Elsewhere,
                                    Events = [new EventPlacement(Placement(9), WelcomeEvent, new TilePosition(9, 9))],
                                },
                                map.Chunks
                            ),
                        ]
                        : [map]
                ),
                content.Assets,
                content.Rules,
                content.Localization
            );
        }

        // Damage comes first: its source is nobody, and the page must still be checked for the player.
        private static EventDefinition SharedReward(bool oneAtATime, bool sayFirst)
        {
            EventCommand reward = new EffectsCommand([
                new DamageEffect(1),
                new GiveItemEffect(DialogueQuestTestKit.Gold, 10),
                new SetVariableEffect("looted", VariableScope.World, VariableOperation.Set, 1),
            ]);
            var looted = new VariableCondition("looted", VariableScope.World);
            return Event(
                SharedEvent,
                new EventPage { Commands = sayFirst ? [new SayCommand(new("event.open")), reward] : [reward] },
                new EventPage { Conditions = [looted] }
            ) with
            {
                OneAtATime = oneAtATime,
            };
        }

        private static Guid Placement(int number) => Guid.Parse($"e1000000-0000-4000-8000-{number:D12}");

        private static EventDefinition Event(ContentId<EventDefinition> id, params EventPage[] pages) =>
            new()
            {
                Id = id,
                Name = new("event.name"),
                Pages = [.. pages],
            };
    }
}
