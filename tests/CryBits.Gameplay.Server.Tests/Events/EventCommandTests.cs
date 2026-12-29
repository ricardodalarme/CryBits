using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Events;

public sealed partial class EventTriggerTests
{
    [Fact]
    public void A_typed_command_runs_for_who_typed_it_and_is_not_said()
    {
        var game = new Game(Typed("home"));
        var first = game.Join(1);
        var second = game.Join(2);

        game.Type(first, "/HOME");
        Assert.Empty(game.World.Events<ChatMessageEvent>().ToArray());
        game.Run(3);

        Assert.Equal((1, 0), (game.Ran(first, "chatcommand"), game.Ran(second, "chatcommand")));
    }

    [Fact]
    public void A_command_waits_before_it_works_again()
    {
        var game = new Game(Typed("home", cooldown: 2));
        var player = game.Join(1);

        game.Type(player, "/home");
        game.Run(3);
        game.Type(player, "/home");
        Assert.Equal(CommandRejectionReason.OnCooldown, game.Refusal());
        game.Run(60);
        game.Type(player, "/home");
        game.Run(3);

        Assert.Equal(2, game.Ran(player, "chatcommand"));
    }

    [Fact]
    public void What_is_typed_after_a_command_is_there_for_its_conditions()
    {
        var command = Typed("pay", values: "amount");
        command = command with
        {
            Pages = [command.Pages[0] with { Conditions = [new VariableCondition("arg.amount", Value: 5)] }],
        };
        var game = new Game(command);
        var player = game.Join(1);

        game.Type(player, "/pay");
        Assert.Equal(CommandRejectionReason.InvalidMessage, game.Refusal());
        game.Type(player, "/pay 3");
        Assert.Equal(CommandRejectionReason.Unauthorized, game.Refusal());
        game.Type(player, "/pay 5");
        game.Run(3);

        Assert.Equal(1, game.Ran(player, "chatcommand"));
    }

    [Fact]
    public void A_page_without_commands_says_a_command_is_already_done()
    {
        var daily = Typed("daily", cooldown: 2);
        var first = daily.Pages[0];
        var game = new Game(
            daily with
            {
                Pages = [first, first with { Conditions = [new VariableCondition("done", Value: 1)], Commands = [] }],
            }
        );
        var player = game.Join(1);

        game.Type(player, "/daily");
        game.Run(90);
        game.Set(player, "done", 1);
        game.Type(player, "/daily");
        game.Run(3);
        game.Type(player, "/daily");

        Assert.Empty(game.World.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(1, game.Ran(player, "chatcommand"));
    }

    [Fact]
    public void A_refused_command_that_already_showed_something_keeps_its_wait()
    {
        var buy = Typed("buy", cooldown: 60);
        var pay = new EffectsCommand([new TakeItemEffect(ContentId<ItemDefinition>.New(), 1)]);
        var game = new Game(
            buy with
            {
                Pages = [buy.Pages[0] with { Commands = [new NoticeCommand(new LocalizationKey("events.buy")), pay] }],
            }
        );
        var player = game.Join(1);

        game.Type(player, "/buy");
        game.Run(10);
        game.Type(player, "/buy");

        Assert.Equal(CommandRejectionReason.OnCooldown, game.Refusal());
    }

    [Fact]
    public void Only_so_many_commands_are_read_in_one_tick()
    {
        var game = new Game(Typed("home"));
        var player = game.Join(1);

        game.TypeAtOnce(player, "/help", 4);

        Assert.Equal(CommandRejectionReason.RateLimited, game.Refusal());
    }

    [Fact]
    public void Control_characters_do_not_reach_what_a_command_takes()
    {
        var game = new Game(Typed("home"));
        var player = game.Join(1);

        game.Type(player, "\u0001/home\u0002");
        game.Run(3);

        Assert.Equal(1, game.Ran(player, "chatcommand"));
        Assert.Empty(game.World.Events<ChatMessageEvent>().ToArray());
    }

    [Fact]
    public void Help_lists_only_what_the_player_may_use_now()
    {
        var help = new LocalizationKey("events.help");
        var home = Typed("home");
        var kick = Typed("kick");
        kick = kick with
        {
            Id = ContentId<EventDefinition>.New(),
            Pages = [kick.Pages[0] with { Help = help, Conditions = [new VariableCondition("boss", Value: 1)] }],
        };
        var game = new Game(home with { Pages = [home.Pages[0] with { Help = help }] }, kick);
        var player = game.Join(1);

        game.Type(player, "/help");
        Assert.Equal(home.Id, Assert.Single(game.World.Events<EventCueEvent>().ToArray()).Event);
        game.Set(player, "boss", 1);
        game.Type(player, "/help");

        Assert.Equal([home.Id, kick.Id], game.World.Events<EventCueEvent>().ToArray().Select(static cue => cue.Event));
    }

    private static EventDefinition Typed(string name, int cooldown = 0, string? values = null)
    {
        var definition = Counting(EventTrigger.ChatCommand, name);
        return definition with
        {
            Pages = [definition.Pages[0] with { CooldownSeconds = cooldown, Values = values is null ? [] : [values] }],
        };
    }

    private sealed partial class Game
    {
        public void Type(EntityHandle player, string line)
        {
            World.AddCommand(
                new PlayerCommand<SendChat>(player, 7, new SendChat(ChatChannel.Local, line, string.Empty))
            );
            World.RunPhase(SystemPhase.Simulation, ++_tick);
        }

        public void TypeAtOnce(EntityHandle player, string line, int times)
        {
            for (var index = 0; index < times; index++)
            {
                World.AddCommand(
                    new PlayerCommand<SendChat>(
                        player,
                        (uint)index + 1,
                        new SendChat(ChatChannel.Local, line, string.Empty)
                    )
                );
            }

            World.RunPhase(SystemPhase.Simulation, ++_tick);
        }

        public void Set(EntityHandle player, string name, long value) =>
            World.Variables.SetNumber(VariableScope.Character, World.World.Entities.Key(player).Value, name, value);

        public CommandRejectionReason Refusal()
        {
            var refused = World.Events<CommandRejectedEvent>().ToArray();
            return Assert.Single(refused).Reason;
        }
    }
}
