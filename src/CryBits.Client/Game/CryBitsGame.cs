using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CryBits.Client.Combat;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Maps;
using CryBits.Client.MonoGame;
using CryBits.Client.Quests;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Cutscene;
using CryBits.Client.Screens.Hud;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Screens.Settings;
using CryBits.Client.Script;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.World;
using CryBits.Content.Maps;
using Gum;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Game;

/// <summary>The window: it pumps the session, reads the keyboard and draws the world and interface.</summary>
internal sealed partial class CryBitsGame : Microsoft.Xna.Framework.Game
{
    private readonly ClientGraph _graph;
    private readonly PlayOptions _options;
    private readonly IGameWindow _window;

    [SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Shared with DesktopWindow and the MonoGame game lifetime."
    )]
    private readonly GraphicsDeviceManager _graphics;
    private InputState _inputState = null!;
    private ScreenKeys _keys = null!;
    private GameInput _input = null!;
    private ScreenList _screens = null!;
    private GumInterface _interface = null!;

    [SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Disposed in CryBitsGame.UnloadContent."
    )]
    private WorldView _world = null!;
    private double _elapsed;
    private bool _entered;
    private bool _captured;

    public CryBitsGame(ClientGraph graph, PlayOptions options, IGameWindow window)
    {
        _graph = graph;
        _options = options;
        _window = window;
        _graphics = new GraphicsDeviceManager(this);
        window.Attach(this, _graphics);
        IsMouseVisible = true;
        Window.Title = "CryBits";
        _script =
            options.Script is { } file
                ? ScriptPlayer.Parse(
                    File.ReadAllText(file),
                    Environment.ProcessId.ToString(CultureInfo.InvariantCulture)
                )
            : options.Agent ? ScriptPlayer.Interactive()
            : null;
    }

    protected override void Initialize()
    {
        var optionsPath = Path.Combine(_graph.Game.Root, "user-options.txt");
        var hasOptions = File.Exists(optionsPath);
        var optionsStore = new ClientOptionsStore(optionsPath);
        _screens = new ScreenList(
            _graph.Session,
            _graph.Runtime,
            _graph.World,
            _graph.Player,
            () => _graph.Game.Snapshot,
            optionsStore,
            _graph.Modules.Client
        );
        _inputState = new InputState(_screens.Preferences.Current.Bindings);
        if (!hasOptions && _options.Volume != ClientOptions.DefaultMasterVolume)
        {
            _screens.Get<SettingsWindow>().SetMasterVolume(_options.Volume);
        }

        // The compiled bundle carries the game's interface; a game without one uses the client's default.
        var interfaceFiles = _graph.Game.UiFiles.IsDefaultOrEmpty
            ? InterfaceFiles.FromFolder(Path.Combine(AppContext.BaseDirectory, "ui"))
            : InterfaceFiles.FromBundle(_graph.Game.UiFiles, _graph.Game.Snapshot.Revision);
        interfaceFiles.Mount();
        _interface = new GumInterface(
            this,
            interfaceFiles,
            _screens.Bindings,
            Icon,
            _script,
            () => (GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height),
            _screens.Preferences.WindowPositionFor,
            _screens.Preferences.RememberWindowPosition,
            portrait => _world.Picture(portrait)
        );
        _keys = new ScreenKeys(_interface, _inputState);
        _input = new GameInput(_graph, _screens, _keys);
        _world = new WorldView(
            GraphicsDevice,
            _graph.Game,
            _graph.Game.Snapshot,
            _graph.World,
            _graph.Runtime.Events,
            interfaceFiles,
            () => _graph.Runtime.Prediction
        )
        {
            Modules = _graph.Modules.Bridge,
            Target = () => (_screens.State<PlayerTarget>().Key, _screens.State<PlayerTarget>().Friendly),
            QuestMark = _screens.Get<QuestsWindow>().MarkFor,
        };
        StartSound();
        _screens.Preferences.Changed += ApplyOptions;
        ApplyOptions(_screens.Preferences.Current);
        _interface.Clicked = () => _sound.Play("click");
        Show(_screens.Screen);
        if (_options.User is { } user && _options.Password is { } password)
        {
            _screens.Get<MenusWindow>().LogIn(user, password);
        }

        StartAgent();
        base.Initialize();
    }

    private void ApplyOptions(ClientOptions options)
    {
        _sound.ApplyVolumes(
            options.MasterVolume,
            options.MusicVolume,
            options.SoundVolume,
            options.AmbientVolume,
            options.Mute
        );
        _inputState.SetMap(options.Bindings);
        _world.ReduceFlashing = options.ReduceFlashing;
        _world.LessWeather = options.LessWeather;
        _world.LessEffects = options.LessEffects;
        _world.ScreenShake = !options.NoScreenShake;
        _world.HideSmallNumbers = options.HideSmallNumbers;
        _world.Words = _screens.Context.Texts.Local;
    }

    protected override void Update(GameTime gameTime)
    {
        _elapsed += gameTime.ElapsedGameTime.TotalSeconds;
        _graph.Session.Pump();
        _screens.Update();
        ShowScreen();

        if (!_entered && _screens.Screen == ClientScreen.Characters && _options.Character is { } character)
        {
            _entered = true;
            _screens.Get<MenusWindow>().Play(character);
        }

        FitInterface();
        ServeAgent(gameTime.ElapsedGameTime.TotalSeconds);
        PlayScript(gameTime.ElapsedGameTime.TotalSeconds);
        GumService.Default.Update(gameTime);
        _interface.Update();

        var keyboard = _script?.Keyboard ?? Keyboard.GetState();
        var pad = GamePad.GetState(PlayerIndex.One);
        _inputState.Sample(MonoGameInput.Sample(keyboard, pad));
        _keys.Begin(keyboard, pad);
        if (_window.SwitchFullScreen(_keys.Pressed, _keys.Keyboard.IsKeyDown))
        {
            _keys.End();
            base.Update(gameTime);
            return;
        }

        if (_screens.Screen == ClientScreen.Hud && (IsActive || _script is not null))
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
            _screens.Get<HudWindow>().WatchDanger(CurrentMap());
            if (GumInterface.WorldClick is { } click)
            {
                var parameters = GraphicsDevice.PresentationParameters;
                _input.Click(_world.At(click.X, click.Y, parameters.BackBufferWidth, parameters.BackBufferHeight));
            }

            _input.ReadPlayKeys(gameTime.ElapsedGameTime.TotalSeconds);
        }
        else if (_screens.Screen == ClientScreen.Hud)
        {
            _world.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
        }
        else
        {
            _input.ReadMenuKeys();
        }

        if (_screens.Screen == ClientScreen.Hud && CurrentMap() is { } sky)
        {
            _world.ClockOffset = _graph.Session.Link.ClockOffset;
            _world.TickRate = _graph.Session.Link.TickRate;
            _world.UpdateSky(gameTime.ElapsedGameTime.TotalSeconds, sky, _graph.Runtime.ServerTick);
            _screens.Get<HudWindow>().TellTime(_world.MinuteOfDay);
        }

        var elapsed = (float)gameTime.ElapsedGameTime.TotalSeconds;
        var activeMap = _screens.Screen == ClientScreen.Hud ? CurrentMap() : null;
        Hear(elapsed, activeMap);
        _sound.Music(MusicFor(activeMap), elapsed);
        _keys.End();
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        if (Minimised)
        {
            base.Draw(gameTime);
            return;
        }

        var activeMap = _screens.Screen == ClientScreen.Hud ? CurrentMap() : null;
        var minimap = _screens.Get<MinimapWindow>();
        minimap.AttachTexture(
            activeMap is not null ? _world.RenderMinimap(activeMap, _graph.Player.Key, minimap, InterfaceScale) : null
        );
        var mapWindow = _screens.Get<MapWindow>();
        mapWindow.AttachTexture(
            activeMap is not null
                ? _world.RenderWholeMap(activeMap, _graph.Player.Key, mapWindow, InterfaceScale)
                : null
        );

        GraphicsDevice.Clear(new Color(14, 16, 22));
        if (activeMap is { } map)
        {
            _world.Draw(map, _graph.Player.Key, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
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

    private const string CutsceneScreen = "Cutscene";

    private void Show(ClientScreen screen)
    {
        _interface.Show(screen.ToString());
        _screens.Shown(screen.ToString(), _interface);
        if (screen == ClientScreen.Hud)
        {
            _input.Reset();
            foreach (var window in _options.Open?.Split(',') ?? [])
            {
                if (_screens.Bindings.Actions.TryGetValue("rpg.toggle_" + window, out var toggle))
                {
                    toggle();
                }
            }
        }
    }

    // A scene has a screen file of its own, so the rest of the interface is out of the way. A game
    // without one keeps what it shows.
    private void ShowScreen()
    {
        var scene = _screens.Get<CutsceneWindow>();
        var line = _world.SceneLine;
        scene.Speaker = line is { Speaker.IsEmpty: false } ? _world.SceneWords(line.Speaker) : string.Empty;
        scene.Line = line is null ? string.Empty : _world.SceneWords(line.Text);
        var wanted =
            _screens.Screen == ClientScreen.Hud && scene.IsOpen && _interface.Has(CutsceneScreen)
                ? CutsceneScreen
                : _screens.Screen.ToString();
        if (_interface.ScreenName == wanted)
        {
            return;
        }

        if (wanted == CutsceneScreen)
        {
            _interface.Show(CutsceneScreen);
        }
        else if (_interface.ScreenName == CutsceneScreen && _screens.Screen == ClientScreen.Hud)
        {
            // Back from the scene: the windows are as they were.
            _interface.Show(wanted);
            _screens.Shown(wanted, _interface);
        }
        else
        {
            Show(_screens.Screen);
        }
    }

    private MapContent? CurrentMap()
    {
        var content = _graph.Game.Snapshot;
        foreach (var map in content.Maps.All)
        {
            if (map.Definition.Id == _graph.World.CurrentMap)
            {
                return map;
            }
        }

        return null;
    }

    private void Capture(string path)
    {
        var width = GraphicsDevice.PresentationParameters.BackBufferWidth;
        var height = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[width * height];
        GraphicsDevice.GetBackBufferData(pixels);
        using var texture = new Texture2D(GraphicsDevice, width, height);
        texture.SetData(pixels);
        try
        {
            using var file = File.Create(path);
            texture.SaveAsPng(file, width, height);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _captureFailure = $"The screenshot was not written: {exception.Message}";
        }
    }
}
