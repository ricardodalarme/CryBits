using CryBits.Core.Math;
using CryBits.Simulation.Movement.Free;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Movement.Playground;

/// <summary>A room for trying the free movement kernel and tuning its numbers.</summary>
internal sealed class PlaygroundGame : Game
{
    private const int TilePixels = 48;
    private const int TicksPerSecond = 30;

    private static readonly string[] Room =
    [
        "####################",
        "#........#.........#",
        "#........#.........#",
        "#..##....#....#....#",
        "#..##.........#....#",
        "#........#....#....#",
        "#........#.........#",
        "####.#####..#.#.#..#",
        "#..................#",
        "#....#..#....#.....#",
        "#.....##......#....#",
        "#..................#",
        "####################",
    ];

    private readonly string? _screenshot;
    private Grid _walls = new(Room);
    private SpriteBatch _batch = null!;
    private Texture2D _pixel = null!;
    private KeyboardState _previous;
    private WorldPosition _position = new TilePosition(3, 8).ToWorldCenter();
    private BodyBox _body = new(320, 224);
    private int _walk = 140;
    private int _run = 220;
    private int _nudge = 256;
    private MoveHits _hits;

    public PlaygroundGame(string? screenshot)
    {
        _screenshot = screenshot;
        _ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = Room[0].Length * TilePixels,
            PreferredBackBufferHeight = Room.Length * TilePixels,
        };
        TargetElapsedTime = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / TicksPerSecond);
        IsMouseVisible = true;
    }

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _pixel = new Texture2D(GraphicsDevice, 1, 1);
        _pixel.SetData([Color.White]);
    }

    protected override void UnloadContent()
    {
        _pixel.Dispose();
        _batch.Dispose();
    }

    protected override void Update(GameTime gameTime)
    {
        var keys = Keyboard.GetState();
        var pad = GamePad.GetState(PlayerIndex.One);
        if (keys.IsKeyDown(Keys.Escape))
        {
            Exit();
        }

        Tune(keys);
        _previous = keys;

        var x = Axis(keys, Keys.Left, Keys.A, Keys.Right, Keys.D) + Axis(pad.DPad.Left, pad.DPad.Right);
        var y = Axis(keys, Keys.Up, Keys.W, Keys.Down, Keys.S) + Axis(pad.DPad.Up, pad.DPad.Down);
        var heading = Heading.FromVector(x, y);
        var stick = pad.ThumbSticks.Left;
        if (heading == Heading.None && stick.LengthSquared() > 0.09f)
        {
            heading = Heading.FromVector((int)(stick.X * 1000), (int)(-stick.Y * 1000));
        }

        var running = keys.IsKeyDown(Keys.LeftShift) || pad.Buttons.A == ButtonState.Pressed;
        Step(heading, running ? _run : _walk);
        Window.Title = $"walk {_walk} (1/2)  run {_run} (3/4)  body {_body.HalfWidth * 2}x{_body.HalfHeight * 2} (5/6, 7/8)  "
            + $"nudge {_nudge} (9/0)  hits {_hits}";
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        if (_screenshot is not null)
        {
            // Up and right from the start: a slide along a wall, then through the gap.
            for (var tick = 0; tick < 40; tick++)
            {
                Step(Heading.FromVector(2, -1), _walk);
            }
        }

        GraphicsDevice.Clear(new Color(58, 92, 62));
        _batch.Begin();
        for (var y = 0; y < Room.Length; y++)
        {
            for (var x = 0; x < Room[y].Length; x++)
            {
                if (Room[y][x] == '#')
                {
                    _batch.Draw(_pixel, new Rectangle(x * TilePixels, y * TilePixels, TilePixels - 1, TilePixels - 1), Color.SlateGray);
                }
            }
        }

        // The character is taller than the box at its feet.
        var left = Pixels(_position.X - _body.HalfWidth);
        var top = Pixels(_position.Y - _body.HalfHeight);
        var width = Pixels(_position.X + _body.HalfWidth) - left;
        var height = Pixels(_position.Y + _body.HalfHeight) - top;
        _batch.Draw(_pixel, new Rectangle(left, top + height - TilePixels, width, TilePixels), Color.Goldenrod * 0.6f);
        _batch.Draw(_pixel, new Rectangle(left, top, width, height), Color.OrangeRed);
        _batch.End();

        if (_screenshot is not null)
        {
            Save(_screenshot);
            Exit();
        }

        base.Draw(gameTime);
    }

    private static int Pixels(int units) => IntegerMath.FloorDiv(units * TilePixels, WorldUnits.PerTile);

    private static int Axis(KeyboardState keys, Keys low, Keys lowAlternate, Keys high, Keys highAlternate) =>
        (keys.IsKeyDown(high) || keys.IsKeyDown(highAlternate) ? 1 : 0)
        - (keys.IsKeyDown(low) || keys.IsKeyDown(lowAlternate) ? 1 : 0);

    private static int Axis(ButtonState low, ButtonState high) =>
        (high == ButtonState.Pressed ? 1 : 0) - (low == ButtonState.Pressed ? 1 : 0);

    private void Step(Heading heading, int speed)
    {
        var result = FreeMovementKernel.Move(_walls, _position, _body, heading, speed, _nudge);
        _position = result.Position;
        _hits = result.Hits;
    }

    private void Tune(KeyboardState keys)
    {
        bool Pressed(Keys key) => keys.IsKeyDown(key) && _previous.IsKeyUp(key);
        int Change(Keys down, Keys up, int value, int step, int max) =>
            Math.Clamp(value + (Pressed(up) ? step : 0) - (Pressed(down) ? step : 0), step, max);

        _walk = Change(Keys.D1, Keys.D2, _walk, 10, 1000);
        _run = Change(Keys.D3, Keys.D4, _run, 10, 1000);
        var body = new BodyBox(
            Change(Keys.D5, Keys.D6, _body.HalfWidth, 32, 512),
            Change(Keys.D7, Keys.D8, _body.HalfHeight, 32, 512));

        // A body must not grow into a wall it is touching.
        if (FreeMovementKernel.Fits(_walls, _position, body))
        {
            _body = body;
        }

        _nudge = Pressed(Keys.D9) ? Math.Max(0, _nudge - 32) : _nudge + (Pressed(Keys.D0) && _nudge < 512 ? 32 : 0);
    }

    private void Save(string path)
    {
        var width = GraphicsDevice.PresentationParameters.BackBufferWidth;
        var height = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height];
        GraphicsDevice.GetBackBufferData(pixels);
        using var texture = new Texture2D(GraphicsDevice, width, height);
        texture.SetData(pixels);
        using var file = File.Create(path);
        texture.SaveAsPng(file, width, height);
    }

    private readonly record struct Grid(string[] Rows) : IWallGrid
    {
        public bool IsSolid(TilePosition tile) =>
            tile.Y < 0 || tile.Y >= Rows.Length || tile.X < 0 || tile.X >= Rows[tile.Y].Length
            || Rows[tile.Y][tile.X] == '#';
    }
}
