using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Events;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Tests.Systems.Events;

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
            World.AddCommand(new ChatCommand(player, 7, ChatChannel.Local, FixedString256.From(line), default));
            World.RunPhase(SystemPhase.Simulation, ++_tick);
        }

        public CommandRejectionReason Refusal()
        {
            var refused = World.Events<CommandRejectedEvent>().ToArray();
            return Assert.Single(refused).Reason;
        }
    }
}
