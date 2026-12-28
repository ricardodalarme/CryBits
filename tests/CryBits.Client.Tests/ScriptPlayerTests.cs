using CryBits.Client.Script;
using CryBits.Client.Settings;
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
            [
                (0, ButtonState.Released),
                (0, ButtonState.Pressed),
                (50, ButtonState.Pressed),
                (100, ButtonState.Pressed),
                (100, ButtonState.Released),
                (100, ButtonState.Released),
            ],
            states
        );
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

    [Fact]
    public void Resizing_the_window_updates_layout_so_the_first_click_lands_on_target()
    {
        var script = ScriptPlayer.Parse("size 1600x816\nclick TradeNearby:0\nclick InventoryButton\nquit", "1");
        var window = new ResizableWindow(1280, 720);

        var presses = new List<Point>();
        while (!script.Finished)
        {
            script.Step(0.02, window);
            if (script.Mouse.LeftButton == ButtonState.Pressed)
            {
                presses.Add(new Point(script.Mouse.X, script.Mouse.Y));
            }
        }

        Assert.Null(script.Failure);
        Assert.Equal(2, presses.Count);
        Assert.Equal(window.Locate("TradeNearby", 0), presses[0]);
        Assert.Equal(window.Locate("InventoryButton", null), presses[1]);
        // At 1600x816 (scale 1), centered TradeWindow (width 332) starts at x=634 (not 474 from 1280x720).
        Assert.InRange(presses[0].X, 644, 956);
        // Right-anchored InventoryButton shifts right with the 1600px width.
        Assert.InRange(presses[1].X, 1340, 1462);
    }

    private sealed class ResizableWindow : IScriptTarget
    {
        private readonly Gum.Wireframe.GraphicalUiElement _root;
        private readonly Gum.Wireframe.GraphicalUiElement _tradeRow;
        private readonly Gum.Wireframe.GraphicalUiElement _inventoryButton;
        private int _width;
        private int _height;

        public ResizableWindow(int width, int height)
        {
            _root = new Gum.Wireframe.GraphicalUiElement(new RenderingLibrary.Graphics.InvisibleRenderable())
            {
                WidthUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent,
                HeightUnits = Gum.DataTypes.DimensionUnitType.RelativeToParent,
            };
            var tradeWindow = new Gum.Wireframe.GraphicalUiElement(new RenderingLibrary.Graphics.InvisibleRenderable())
            {
                XUnits = Gum.Converters.GeneralUnitType.PixelsFromMiddle,
                XOrigin = RenderingLibrary.Graphics.HorizontalAlignment.Center,
                Y = 82,
                Width = 332,
                Height = 430,
            };
            _tradeRow = new Gum.Wireframe.GraphicalUiElement(new RenderingLibrary.Graphics.InvisibleRenderable())
            {
                X = 10,
                Y = 70,
                Width = 312,
                Height = 28,
            };
            tradeWindow.Children.Add(_tradeRow);
            _inventoryButton = new Gum.Wireframe.GraphicalUiElement(new RenderingLibrary.Graphics.InvisibleRenderable())
            {
                XUnits = Gum.Converters.GeneralUnitType.PixelsFromLarge,
                XOrigin = RenderingLibrary.Graphics.HorizontalAlignment.Right,
                X = -138,
                YUnits = Gum.Converters.GeneralUnitType.PixelsFromLarge,
                YOrigin = RenderingLibrary.Graphics.VerticalAlignment.Bottom,
                Y = -112,
                Width = 122,
                Height = 28,
            };
            _root.Children.Add(tradeWindow);
            _root.Children.Add(_inventoryButton);
            Resize(width, height);
        }

        public string ScreenName => "Hud";

        public Point? Locate(string name, int? index)
        {
            var element = (name, index) switch
            {
                ("TradeNearby", 0) => _tradeRow,
                ("InventoryButton", null) => _inventoryButton,
                _ => null,
            };
            if (element is null)
            {
                return null;
            }

            var scale = Display.InterfaceScale(_width, _height);
            return new Point(
                (int)((element.AbsoluteLeft + (element.AbsoluteWidth / 2)) * scale),
                (int)((element.AbsoluteTop + (element.AbsoluteHeight / 2)) * scale)
            );
        }

        public string? TextOf(string name) => string.Empty;

        public void Screenshot(string path) { }

        public void Resize(int width, int height)
        {
            _width = width;
            _height = height;
            var scale = Display.InterfaceScale(width, height);
            Gum.Wireframe.GraphicalUiElement.CanvasWidth = width / scale;
            Gum.Wireframe.GraphicalUiElement.CanvasHeight = height / scale;
            _root.UpdateLayout();
        }
    }

    private sealed class Window : IScriptTarget
    {
        public string ScreenName => "Login";

        public Point? Locate(string name, int? index) => new Point(10, 20);

        public string? TextOf(string name) => "hello";

        public void Screenshot(string path) { }

        public void Resize(int width, int height) { }
    }
}
