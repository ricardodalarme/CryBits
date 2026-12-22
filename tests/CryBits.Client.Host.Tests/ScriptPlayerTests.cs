using CryBits.Client.Host.Script;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Host.Tests;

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

        script.Step(10, window);
        Assert.False(script.Finished);
        script.Step(10, window);

        Assert.Contains("line 1", script.Failure, StringComparison.Ordinal);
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
