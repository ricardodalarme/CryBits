using System.Globalization;
using CryBits.Client.Commands;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Script;
using CryBits.Client.World;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using CryBits.Contracts.Movement.Free;
using Gum;
using Gum.Forms.Controls;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client;

/// <summary>The window: it pumps the session, reads the keyboard and draws the world and interface.</summary>
internal sealed partial class CryBitsGame : Game
{
    private const int ReachUnits = 2 * 1024;

    private readonly ClientGraph _graph;
    private readonly LaunchOptions _options;
    private readonly GraphicsDeviceManager _graphics;
    private readonly InputTickClock _inputTick = new(ticksPerSecond: 30);
    private ClientScreens _screens = null!;
    private GumInterface _interface = null!;
    private WorldView _world = null!;
    private KeyboardState _previous;
    private double _elapsed;
    private bool _entered;
    private bool _captured;
    private bool _moving;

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
        _script = options.Script is { } file
            ? ScriptPlayer.Parse(File.ReadAllText(file), Environment.ProcessId.ToString(CultureInfo.InvariantCulture))
            : null;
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
            _screens.Bindings,
            Icon,
            _script);
        _world = new WorldView(
            GraphicsDevice,
            _graph.Game,
            _graph.Game.Snapshot,
            _graph.World,
            _graph.Runtime.Events,
            Path.Combine(Path.GetDirectoryName(_interface.ProjectPath)!, "FontCache"),
            () => _graph.Runtime.Prediction);
        StartSound();
        _interface.Clicked = () => _sound.Play("click");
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

        FitInterface();
        _interface.Update();
        PlayScript(gameTime.ElapsedGameTime.TotalSeconds);
        GumService.Default.Update(gameTime);

        KeyboardState keyboard = _script?.Keyboard ?? Keyboard.GetState();
        if (_screens.Screen == "Hud" && (IsActive || _script is not null))
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
            ReadKeys(keyboard, gameTime.ElapsedGameTime.TotalSeconds);
        }
        else if (_screens.Screen == "Hud")
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
        }
        else if (keyboard.IsKeyDown(Keys.Enter) && _previous.IsKeyUp(Keys.Enter) && GumInterface.HasKeyboardFocus)
        {
            _screens.Submit();
        }

        Hear(keyboard);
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
        CaptureForScript();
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
        if (screen is "Login" or "Register")
        {
            _screens.Credentials = () =>
                (_interface.TextBox("Username").Text ?? string.Empty, _interface.PasswordBox("Password").Password ?? string.Empty);
            if (screen == "Register")
            {
                _screens.ConfirmPassword = () => _interface.PasswordBox("Confirm").Password ?? string.Empty;
            }

            _interface.TextBox("Username").IsFocused = true;
        }
        else if (screen == "Characters")
        {
            _screens.NewCharacterName = () => _interface.TextBox("CharacterName").Text ?? string.Empty;
        }
        else
        {
            _inputTick.Reset();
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
        var content = _graph.Game.Snapshot;
        foreach (MapContent map in content.Maps.All)
        {
            if (map.Definition.Id == _graph.World.CurrentMap)
            {
                return map;
            }
        }

        return null;
    }

    private void ReadKeys(KeyboardState keyboard, double seconds)
    {
        bool Pressed(Keys key) => keyboard.IsKeyDown(key) && _previous.IsKeyUp(key);

        TextBox chat = _interface.TextBox("ChatBox");
        if (chat.IsFocused)
        {
            Stand();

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
            Stand();
            _inputTick.Reset();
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

        // One movement input per server tick, including standing, so prediction and the server process
        // the same stream of sequences.
        if (!_inputTick.Advance(seconds))
        {
            return;
        }

        (Heading heading, bool run) = HeldHeading(keyboard);
        _moving = heading != Heading.None;
        _ = _graph.Session.SendMoveAsync(heading, run);
    }

    private void Stand()
    {
        if (_moving)
        {
            _moving = false;
            _ = _graph.Session.SendMoveAsync(Heading.None, run: false);
        }
    }

    private static (Heading Heading, bool Run) HeldHeading(KeyboardState keyboard)
    {
        int Axis(Keys negative, Keys alternative, Keys positive, Keys other) =>
            (keyboard.IsKeyDown(positive) || keyboard.IsKeyDown(other) ? 1 : 0)
            - (keyboard.IsKeyDown(negative) || keyboard.IsKeyDown(alternative) ? 1 : 0);

        int x = Axis(Keys.A, Keys.Left, Keys.D, Keys.Right);
        int y = Axis(Keys.W, Keys.Up, Keys.S, Keys.Down);
        float stickX = 0f;
        float stickY = 0f;
        bool run = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);

        GamePadState pad = GamePad.GetState(PlayerIndex.One);
        if (pad.IsConnected)
        {
            if (x == 0 && y == 0)
            {
                x = (pad.DPad.Right == ButtonState.Pressed ? 1 : 0) - (pad.DPad.Left == ButtonState.Pressed ? 1 : 0);
                y = (pad.DPad.Down == ButtonState.Pressed ? 1 : 0) - (pad.DPad.Up == ButtonState.Pressed ? 1 : 0);
            }

            stickX = pad.ThumbSticks.Left.X;
            stickY = pad.ThumbSticks.Left.Y;
            run |= pad.Buttons.RightShoulder == ButtonState.Pressed || pad.Triggers.Right > 0.5f;
        }

        return (MovementInput.ToHeading(x, y, stickX, stickY), run);
    }

    private void Talk()
    {
        if (Nearest(EntityKind.Npc) is { } npc)
        {
            _screens.Send(() => _graph.Session.InteractAsync(npc.Key));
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
            var corpse = entity.Kind == EntityKind.Npc && entity.Vitals is { MaxHp: > 0, Hp: <= 0 };
            if (corpse || entity.Key == self.Key || !kinds.Contains(entity.Kind))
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
