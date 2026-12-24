using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Tests.Systems.Core;
using CryBits.Simulation.Tests.Systems.Dialogues;
using CryBits.Simulation.Variables;
using Kit = CryBits.Simulation.Tests.Systems.Dialogues.DialogueQuestTestKit;

namespace CryBits.Simulation.Tests.Systems.Events;

public sealed class EventSystemTests
{
    private const int Chest = 0;
    private const int Gate = 1;
    private const int Lever = 2;

    private static readonly ContentId<EventDefinition> ChestEvent = new(Guid.Parse("e0000000-0000-4000-8000-000000000001"));
    private static readonly ContentId<EventDefinition> GateEvent = new(Guid.Parse("e0000000-0000-4000-8000-000000000002"));
    private static readonly ContentId<EventDefinition> LeverEvent = new(Guid.Parse("e0000000-0000-4000-8000-000000000003"));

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
        var player = game.Join(1, Kit.FullExcept());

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

    [Fact]
    public void Events_out_of_reach_unknown_or_answered_out_of_turn_are_refused()
    {
        var game = new Game();
        var player = game.Join(1);

        game.World.MoveTo(player, new TilePosition(7, 7));
        Assert.Equal(CommandRejectionReason.OutOfRangeTarget, game.Use(player, Chest));
        Assert.Equal(CommandRejectionReason.UnknownTarget, game.Use(player, 40));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Answer(player, 0, EventAnswerCommand.Continue));

        game.World.MoveTo(player, new TilePosition(3, 4));
        Assert.Null(game.Use(player, Chest));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Answer(player, 3, EventAnswerCommand.Continue));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Answer(player, 0, 0));
        Assert.Equal(CommandRejectionReason.InvalidState, game.Use(player, Lever));
        Assert.Equal(0, game.Gold(player));
    }

    private sealed class Game
    {
        private long _tick;

        public Game() => World = new DialogueQuestZone(Content());

        public DialogueQuestZone World { get; }

        public EntityHandle Join(int key, InventoryState? inventory = null)
        {
            var player = World.AddPlayer(key, new TilePosition(3, 4), inventory);
            Run(8);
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

        public CommandRejectionReason? Use(EntityHandle player, int placement)
        {
            World.AddCommand(new EventInteractCommand(player, 1, placement));
            return Run(1);
        }

        public CommandRejectionReason? Answer(EntityHandle player, int step, int choice)
        {
            World.AddCommand(new EventAnswerCommand(player, 1, step, choice));
            return Run(1);
        }

        // One thing a player does: answers what is asked, or opens the chest.
        public void PlayOneAction(EntityHandle player)
        {
            var prompt = World.World.Read<EventViews>(player).Prompt;
            if (prompt.IsOpen)
            {
                Answer(player, prompt.Step, prompt.Choices == 0 ? EventAnswerCommand.Continue : 0);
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

        public int Gold(EntityHandle player) => Kit.Quantity(World, player, Kit.Gold);

        public int Page(EntityHandle player, int placement) => World.World.Read<EventViews>(player).PageOf(placement);

        public void SetInventory(EntityHandle player, InventoryState inventory)
        {
            using var write = World.World.Write<InventoryState>(player);
            write.Value = inventory;
        }

        private static ContentSnapshot Content()
        {
            var content = Kit.NewContent();
            var map = content.Maps.Items.Single(one => one.Definition.Id == CoreSystemTestKit.Map);
            map = new MapContent(
                map.Definition with
                {
                    Events =
                    [
                        new EventPlacement(Placement(1), ChestEvent, new TilePosition(3, 3)),
                        new EventPlacement(Placement(2), GateEvent, new TilePosition(6, 6)),
                        new EventPlacement(Placement(3), LeverEvent, new TilePosition(2, 4)),
                    ],
                },
                map.Chunks);

            var opened = new VariableCondition("self.opened");
            var pulled = new VariableCondition("gate", VariableScope.World);
            var events = new DefinitionCatalog<EventDefinition>(
            [
                Event(
                    ChestEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new SayCommand(new("event.open")),
                            new EffectsCommand(
                            [
                                new GiveItemEffect(Kit.Gold, 10),
                                new SetVariableEffect("self.opened", VariableScope.Character, VariableOperation.Set, 1),
                            ]),
                            new SayCommand(new("event.found")),
                            new WaitCommand(2),
                            new ChoicesCommand(new("event.more"), [new EventChoice(new("event.yes"), [], [])]),
                        ],
                    },
                    new EventPage { Conditions = [opened], Commands = [new SayCommand(new("event.empty"))] }),
                Event(GateEvent, new EventPage(), new EventPage { Conditions = [pulled] }),
                Event(
                    LeverEvent,
                    new EventPage
                    {
                        Commands =
                        [
                            new EffectsCommand(
                                [new SetVariableEffect("gate", VariableScope.World, VariableOperation.Set, 1)]),
                        ],
                    }),
            ]);

            return new ContentSnapshot(
                content.Revision,
                content.SchemaVersion,
                content.Definitions with { Events = events },
                new MapCatalog([map]),
                content.Assets,
                content.Rules,
                content.Localization);
        }

        private static Guid Placement(int number) => Guid.Parse($"e1000000-0000-4000-8000-{number:D12}");

        private static EventDefinition Event(ContentId<EventDefinition> id, params EventPage[] pages) =>
            new() { Id = id, Name = new("event.name"), Pages = [.. pages] };
    }
}
