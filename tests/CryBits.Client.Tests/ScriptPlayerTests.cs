using CryBits.Client.Script;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Tests;

public sealed class ScriptPlayerTests
{
    [Fact]
    public void A_click_moves_then_presses_then_releases()
    {
        var script = ScriptPlayer.Parse("click Play\nkey I\ntype hero{id}\nquit", "7");
        var window = new Window();

        var states = new List<(int X, ButtonState Button)>();
        for (var frame = 0; frame < 3; frame++)
        {
            script.Step(0.02, window);
            states.Add((script.Mouse.X, script.Mouse.LeftButton));
        }

        Assert.Equal([(10, ButtonState.Released), (10, ButtonState.Pressed), (10, ButtonState.Released)], states);

        script.Step(0.02, window);
        Assert.True(script.Keyboard.IsKeyDown(Keys.I));
        script.Step(0.02, window);
        Assert.False(script.Keyboard.IsKeyDown(Keys.I));

        script.Step(0.02, window);
        Assert.Equal("hero7", script.Typed);
        script.Step(0.02, window);
        Assert.True(script.Finished);
        Assert.Null(script.Failure);
    }

    [Fact]
    public void An_expectation_that_never_holds_fails_with_its_line()
    {
        var script = ScriptPlayer.Parse("expect Status never", "1");
        var window = new Window();

        script.Step(30, window);
        Assert.False(script.Finished);
        script.Step(30, window);

        Assert.Contains("line 1", script.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public void An_interactive_player_waits_for_commands_and_drags_between_points()
    {
        var script = ScriptPlayer.Interactive();
        var window = new Window();
        script.Step(1, window);
        Assert.True(script.Idle);
        Assert.False(script.Finished);

        script.Add("drag 0,0 100,0");
        var states = new List<(int X, ButtonState Button)>();
        while (!script.Idle)
        {
            script.Step(0.02, window);
            states.Add((script.Mouse.X, script.Mouse.LeftButton));
        }

        Assert.Equal(
            [(0, ButtonState.Released), (0, ButtonState.Pressed), (50, ButtonState.Pressed),
             (100, ButtonState.Pressed), (100, ButtonState.Released), (100, ButtonState.Released)],
            states);
    }

    [Fact]
    public void An_interactive_player_reports_a_failure_and_takes_the_next_command()
    {
        var script = ScriptPlayer.Interactive();
        var window = new Window();
        script.Add("expect Status never");
        script.Step(60, window);

        Assert.NotNull(script.Failure);
        Assert.True(script.Idle);
        Assert.False(script.Finished);

        script.Add("wait 0");
        script.Step(0.02, window);
        Assert.Null(script.Failure);
    }

    [Fact]
    public void An_unknown_command_is_refused() =>
        Assert.Throws<FormatException>(() => ScriptPlayer.Parse("dance", "1"));

    private sealed class Window : IScriptTarget
    {
        public string ScreenName => "Login";

        public Point? Locate(string name, int? index) => new Point(10, 20);

        public string? TextOf(string name) => "hello";

        public void Screenshot(string path)
        {
        }

        public void Resize(int width, int height)
        {
        }
    }
}
