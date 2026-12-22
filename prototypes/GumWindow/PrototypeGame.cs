using System.Diagnostics;
using Gum;
using Gum.Forms;
using Gum.Forms.Controls;
using Gum.Managers;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Gum.GueDeriving;
using Microsoft.Xna.Framework.Graphics;
using RenderingLibrary;

/// <summary>Three tile layers, 500 moving sprites and a HUD from a Gum project, with frame timings.</summary>
internal sealed class PrototypeGame : Game
{
    private const int Tile = 32;
    private const int SpriteCount = 500;
    private const int WarmUpFrames = 120;
    private static readonly string[] Parts = ["map", "sprites", "ui update", "ui draw", "frame"];

    private readonly Options _options;
    private readonly GraphicsDeviceManager _graphics;
    private readonly List<double>[] _times = [.. Parts.Select(_ => new List<double>(4096))];
    private readonly (Vector2 Position, Vector2 Velocity, Color Tint)[] _sprites = new (Vector2, Vector2, Color)[SpriteCount];

    private SpriteBatch _batch = null!;
    private Texture2D _atlas = null!;
    private NamedBindings _bindings = null!;
    private Button _button = null!;
    private TextBox _chat = null!;
    private Func<int> _bundleReads = null!;
    private int _health = 100;
    private int _opened;
    private int _frame;
    private long _previousFrame;

    public PrototypeGame(Options options)
    {
        _options = options;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = (int)(1280 * options.Scale),
            PreferredBackBufferHeight = (int)(720 * options.Scale),
            SynchronizeWithVerticalRetrace = false,
        };
        IsFixedTimeStep = false;
        IsMouseVisible = true;
        InactiveSleepTime = TimeSpan.Zero;
        Window.Title = "CryBits E04-01 prototype";
    }

    protected override void Initialize()
    {
        var (project, reads) = BundledInterface.Mount(Path.Combine(AppContext.BaseDirectory, "ui"), "Hud.gumj", _options.Font);
        _bundleReads = reads;
        var loaded = GumService.Default.Initialize(this, project)
            ?? throw new InvalidDataException("The Gum project did not load.");
        if (_options.Font is not null)
        {
            // Adds a glyph to the live atlas the first time a text needs it.
            TextRuntime.UseAutomaticFontGrowth = true;
            GumService.Default.UseKernSmith();
        }

        GumService.Default.UseKeyboardDefaults();
        GumService.Default.UseGamepadDefaults();

        // 150 % is one zoom for both the world and the interface.
        SystemManagers.Default.Renderer.Camera.Zoom = _options.Scale;
        GraphicalUiElement.CanvasWidth = 1280;
        GraphicalUiElement.CanvasHeight = 720;

        var screen = loaded.Screens.Single(s => s.Name == "Hud");
        GraphicalUiElement root = screen.ToGraphicalUiElement();
        root.AddToRoot();
        _bindings = new NamedBindings(
            screen,
            root,
            new Dictionary<string, Func<string>> { ["player.health"] = () => $"Health {_health}/100   inventory opened {_opened}x" },
            new Dictionary<string, Action> { ["rpg.open_inventory"] = () => _opened++ });
        _button = root.FindFormsControl<Button>("InventoryButton")!;
        _chat = root.FindFormsControl<TextBox>("ChatBox")!;

        base.Initialize();
    }

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _atlas = AtlasFromMemory();
        var random = new Random(1);
        for (int i = 0; i < SpriteCount; i++)
        {
            _sprites[i] = (
                new Vector2(random.Next(1248), random.Next(672)),
                new Vector2(random.Next(-90, 91), random.Next(-90, 91)),
                new Color(random.Next(96, 256), random.Next(96, 256), random.Next(96, 256)));
        }
    }

    protected override void Update(GameTime gameTime)
    {
        float seconds = (float)gameTime.ElapsedGameTime.TotalSeconds;
        for (int i = 0; i < SpriteCount; i++)
        {
            ref var sprite = ref _sprites[i];
            sprite.Position += sprite.Velocity * seconds;
            if (sprite.Position.X is < 0 or > 1248) sprite.Velocity.X = -sprite.Velocity.X;
            if (sprite.Position.Y is < 0 or > 672) sprite.Velocity.Y = -sprite.Velocity.Y;
            sprite.Position = Vector2.Clamp(sprite.Position, Vector2.Zero, new Vector2(1248, 672));
        }

        if (_frame == 30)
        {
            // Exercises both bindings and the text box's own character path without a person.
            _button.PerformClick();
            _health = 80;
            _chat.IsFocused = true;
            foreach (char c in _options.Text)
                _chat.HandleCharEntered(c);
        }

        long start = Stopwatch.GetTimestamp();
        _bindings.Refresh();
        GumService.Default.Update(gameTime);
        Record(2, start);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        long now = Stopwatch.GetTimestamp();
        if (_frame > WarmUpFrames && _previousFrame != 0)
            _times[4].Add(Stopwatch.GetElapsedTime(_previousFrame, now).TotalMilliseconds);
        _previousFrame = now;

        GraphicsDevice.Clear(Color.Black);
        var zoom = Matrix.CreateScale(_options.Scale);

        long start = Stopwatch.GetTimestamp();
        _batch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: zoom);
        for (int layer = 0; layer < 3; layer++)
            for (int y = 0; y < 23; y++)
                for (int x = 0; x < 40; x++)
                {
                    // The ground is full; the two layers above it are sparse, like a real map.
                    if (layer > 0 && (x * 7 + y * 13 + layer * 5) % (4 * layer) != 0) continue;
                    int cell = layer == 0 ? (x + y) % 2 : layer + 1;
                    _batch.Draw(_atlas, new Vector2(x * Tile, y * Tile), new Rectangle(cell * Tile, 0, Tile, Tile), Color.White);
                }
        _batch.End();
        Record(0, start);

        start = Stopwatch.GetTimestamp();
        _batch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: zoom);
        foreach (var (position, _, tint) in _sprites)
            _batch.Draw(_atlas, Vector2.Floor(position), new Rectangle(4 * Tile, 0, Tile, Tile), tint);
        _batch.End();
        Record(1, start);

        start = Stopwatch.GetTimestamp();
        GumService.Default.Draw();
        Record(3, start);

        if (++_frame == _options.Frames)
        {
            Report();
            Exit();
        }

        base.Draw(gameTime);
    }

    private void Record(int part, long start)
    {
        if (_frame > WarmUpFrames)
            _times[part].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    private void Report()
    {
        Console.WriteLine($"{GraphicsDevice.PresentationParameters.BackBufferWidth}x{GraphicsDevice.PresentationParameters.BackBufferHeight}, scale {_options.Scale}, {GraphicsDevice.Adapter.Description}");
        Console.WriteLine($"window client {Window.ClientBounds.Width}x{Window.ClientBounds.Height}, display {GraphicsDevice.Adapter.CurrentDisplayMode.Width}x{GraphicsDevice.Adapter.CurrentDisplayMode.Height}");
        for (int i = 0; i < Parts.Length; i++)
        {
            var t = _times[i];
            t.Sort();
            Console.WriteLine($"{Parts[i],-10} p50 {t[t.Count / 2]:F3}  p95 {t[t.Count * 95 / 100]:F3}  p99 {t[t.Count * 99 / 100]:F3} ms  ({t.Count} frames)");
        }

        Console.WriteLine($"bundle reads {_bundleReads()}, inventory opened {_opened}, chat \"{_chat.Text}\"");
        if (_options.Shot is { } shot)
        {
            int width = GraphicsDevice.PresentationParameters.BackBufferWidth;
            int height = GraphicsDevice.PresentationParameters.BackBufferHeight;
            var pixels = new Color[width * height];
            GraphicsDevice.GetBackBufferData(pixels);
            using var texture = new Texture2D(GraphicsDevice, width, height);
            texture.SetData(pixels);
            using var file = File.Create(shot);
            texture.SaveAsPng(file, width, height);
        }
    }

    /// <summary>Encodes an atlas to PNG in memory and loads it back, as a bundled image would be.</summary>
    private Texture2D AtlasFromMemory()
    {
        Color[] colours = [new(62, 110, 58), new(70, 122, 64), new(150, 126, 82), new(92, 92, 104), Color.White];
        var pixels = new Color[colours.Length * Tile * Tile];
        for (int cell = 0; cell < colours.Length; cell++)
            for (int y = 0; y < Tile; y++)
                for (int x = 0; x < Tile; x++)
                {
                    bool inside = cell < 2 || (x - 16) * (x - 16) + (y - 16) * (y - 16) < 144;
                    pixels[y * colours.Length * Tile + cell * Tile + x] = inside ? colours[cell] : Color.Transparent;
                }

        using var source = new Texture2D(GraphicsDevice, colours.Length * Tile, Tile);
        source.SetData(pixels);
        using var png = new MemoryStream();
        source.SaveAsPng(png, source.Width, source.Height);
        png.Position = 0;
        return Texture2D.FromStream(GraphicsDevice, png);
    }
}
