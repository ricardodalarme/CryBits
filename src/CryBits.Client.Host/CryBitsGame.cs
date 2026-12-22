using CryBits.Client.Host.Interface;
using CryBits.Client.Host.World;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using Gum;
using Gum.Forms.Controls;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Host;

/// <summary>The window: it pumps the session, reads the keyboard and draws the world and interface.</summary>
internal sealed class CryBitsGame : Game
{
    private const double StepSeconds = 0.05;
    private const int ReachUnits = 2 * 1024;

    private readonly ClientGraph _graph;
    private readonly LaunchOptions _options;
    private readonly GraphicsDeviceManager _graphics;
    private ClientScreens _screens = null!;
    private GumInterface _interface = null!;
    private WorldView _world = null!;
    private KeyboardState _previous;
    private double _sinceStep;
    private double _elapsed;
    private bool _entered;
    private bool _captured;

    public CryBitsGame(ClientGraph graph, LaunchOptions options)
    {
        _graph = graph;
        _options = options;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = options.Size.Width,
            PreferredBackBufferHeight = options.Size.Height,
        };
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "CryBits";
    }

    protected override void Initialize()
    {
        _screens = new ClientScreens(
            _graph.Session,
            _graph.Runtime,
            _graph.World,
            _graph.Player,
            () => _graph.Game.Snapshot);

        // A game folder may ship its own interface; the client carries a plain default.
        var own = Path.Combine(_graph.Game.Root, "ui", "Game.gumj");
        _interface = new GumInterface(
            this,
            File.Exists(own) ? own : Path.Combine(AppContext.BaseDirectory, "ui", "Game.gumj"),
            _screens.Bindings);
        _world = new WorldView(GraphicsDevice, _graph.Game, _graph.Game.Snapshot, _graph.World);
        Show(_screens.Screen);
        if (_options.User is { } user && _options.Password is { } password)
        {
            _screens.LogIn(user, password);
        }

        base.Initialize();
    }

    protected override void Update(GameTime gameTime)
    {
        _elapsed += gameTime.ElapsedGameTime.TotalSeconds;
        _graph.Session.Pump();
        _screens.Update();
        if (_interface.ScreenName != _screens.Screen)
        {
            Show(_screens.Screen);
        }

        if (!_entered && _screens.Screen == "Characters" && _options.Character is { } character)
        {
            _entered = true;
            _screens.Play(character);
        }

        GraphicalUiElement.CanvasWidth = GraphicsDevice.Viewport.Width;
        GraphicalUiElement.CanvasHeight = GraphicsDevice.Viewport.Height;
        _interface.Update();
        GumService.Default.Update(gameTime);

        KeyboardState keyboard = Keyboard.GetState();
        if (_screens.Screen == "Hud" && IsActive)
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds);
            ReadKeys(keyboard, gameTime.ElapsedGameTime.TotalSeconds);
        }
        else if (_screens.Screen == "Hud")
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds);
        }

        _previous = keyboard;
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(14, 16, 22));
        if (_screens.Screen == "Hud" && CurrentMap() is { } map)
        {
            _world.Draw(
                map,
                _graph.Player.Key,
                GraphicsDevice.Viewport.Width,
                GraphicsDevice.Viewport.Height);
        }

        GumService.Default.Draw();
        if (!_captured && _options.Screenshot is { } path && _elapsed >= _options.ScreenshotAfter)
        {
            _captured = true;
            Capture(path);
            Exit();
        }

        base.Draw(gameTime);
    }

    private void Show(string screen)
    {
        _interface.Show(screen);
        if (screen == "Login")
        {
            _screens.Credentials = () =>
                (_interface.TextBox("Username").Text ?? string.Empty, _interface.PasswordBox("Password").Password ?? string.Empty);
        }
        else if (screen == "Characters")
        {
            _screens.NewCharacterName = () => _interface.TextBox("CharacterName").Text ?? string.Empty;
        }
        else
        {
            foreach (var window in _options.Open?.Split(',') ?? [])
            {
                if (_screens.Bindings.Actions.TryGetValue("rpg.toggle_" + window, out var toggle))
                {
                    toggle();
                }
            }
        }
    }

    private MapContent? CurrentMap()
    {
        // Snapshots name no map yet, so the client assumes the class's starting map.
        var content = _graph.Game.Snapshot;
        var replicated = _screens.Player?.Profile?.Class;
        var chosen = Guid.TryParse(_graph.Player.ClassId, out var id) ? new ContentId<ClassDefinition>(id) : default;
        if (content.Definitions.Classes.TryGet(replicated ?? chosen, out var definition))
        {
            foreach (MapContent map in content.Maps.All)
            {
                if (map.Definition.Id == definition.StartMap)
                {
                    return map;
                }
            }
        }

        return content.Maps.Count > 0 ? content.Maps.All[0] : null;
    }

    private void ReadKeys(KeyboardState keyboard, double seconds)
    {
        bool Pressed(Keys key) => keyboard.IsKeyDown(key) && _previous.IsKeyUp(key);

        TextBox chat = _interface.TextBox("ChatBox");
        if (chat.IsFocused)
        {
            if (Pressed(Keys.Enter) || Pressed(Keys.Escape))
            {
                if (Pressed(Keys.Enter) && !string.IsNullOrWhiteSpace(chat.Text))
                {
                    _screens.Say(chat.Text);
                }

                chat.Text = string.Empty;
                chat.IsFocused = false;
            }

            return;
        }

        if (Pressed(Keys.Enter))
        {
            chat.IsFocused = true;
            return;
        }

        if (Pressed(Keys.I))
        {
            _screens.InventoryOpen = !_screens.InventoryOpen;
        }

        if (Pressed(Keys.C))
        {
            _screens.CharacterOpen = !_screens.CharacterOpen;
        }

        if (Pressed(Keys.G))
        {
            _screens.EquipmentOpen = !_screens.EquipmentOpen;
        }

        if (Pressed(Keys.Escape))
        {
            _screens.Shop = null;
            _screens.InventoryOpen = _screens.CharacterOpen = _screens.EquipmentOpen = false;
        }

        if (Pressed(Keys.Space) && Nearest(EntityKind.Npc, EntityKind.Player) is { } foe)
        {
            _screens.Send(() => _graph.Session.AttackAsync(foe.Key));
        }

        if (Pressed(Keys.F) && Nearest(EntityKind.GroundItem) is { } loot)
        {
            _screens.Send(() => _graph.Session.PickUpAsync(loot.Key));
        }

        if (Pressed(Keys.E))
        {
            Talk();
        }

        _sinceStep += seconds;
        if (_sinceStep >= StepSeconds && HeldDirection(keyboard) is { } direction)
        {
            _sinceStep = 0;
            var run = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
            // Rejected steps are normal while the previous one is still running, so nothing is logged.
            _ = _graph.Session.SendStepAsync(direction, run);
        }
    }

    private static Direction? HeldDirection(KeyboardState keyboard)
    {
        if (keyboard.IsKeyDown(Keys.W) || keyboard.IsKeyDown(Keys.Up))
        {
            return Direction.Up;
        }

        if (keyboard.IsKeyDown(Keys.S) || keyboard.IsKeyDown(Keys.Down))
        {
            return Direction.Down;
        }

        if (keyboard.IsKeyDown(Keys.A) || keyboard.IsKeyDown(Keys.Left))
        {
            return Direction.Left;
        }

        return keyboard.IsKeyDown(Keys.D) || keyboard.IsKeyDown(Keys.Right) ? Direction.Right : null;
    }

    private void Talk()
    {
        if (Nearest(EntityKind.Npc) is { Npc: { } npc }
            && _graph.Game.Snapshot.Definitions.Npcs.TryGet(npc, out var definition)
            && definition.Shop is { } shop)
        {
            _screens.Shop = shop;
            _screens.InventoryOpen = true;
        }
    }

    private ReplicaEntity? Nearest(params EntityKind[] kinds)
    {
        if (_screens.Player is not { } self)
        {
            return null;
        }

        ReplicaEntity? best = null;
        long bestDistance = (long)ReachUnits * ReachUnits;
        foreach (ReplicaEntity entity in _graph.World.Entities)
        {
            if (entity.Key == self.Key || !kinds.Contains(entity.Kind))
            {
                continue;
            }

            long x = entity.Position.World.X - self.Position.World.X;
            long y = entity.Position.World.Y - self.Position.World.Y;
            if ((x * x) + (y * y) <= bestDistance)
            {
                best = entity;
                bestDistance = (x * x) + (y * y);
            }
        }

        return best;
    }

    private void Capture(string path)
    {
        var width = GraphicsDevice.PresentationParameters.BackBufferWidth;
        var height = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height];
        GraphicsDevice.GetBackBufferData(pixels);
        using var texture = new Texture2D(GraphicsDevice, width, height);
        texture.SetData(pixels);
        using FileStream file = File.Create(path);
        texture.SaveAsPng(file, width, height);
    }
}
