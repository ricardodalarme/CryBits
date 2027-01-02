using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CryBits.Client.Audio;
using CryBits.Client.Combat;
using CryBits.Client.Cutscenes;
using CryBits.Client.Hud;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Maps;
using CryBits.Client.Menus;
using CryBits.Client.MonoGame;
using CryBits.Client.Quests;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Settings;
using CryBits.Client.Script;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.World;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using Gum;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Game;

/// <summary>The window: it pumps the session, reads the keyboard and draws the world and interface.</summary>
/// <summary>
/// <c>--agent stdio</c>: takes one command per line on standard input and, once the window has settled,
/// answers with one line of JSON that describes what is on screen. Only the program that started the
/// window can write to it.
/// </summary>
/// <summary>Item pictures for the interface.</summary>
/// <summary>What the player hears.</summary>
/// <summary>Scripted input, the interface scale and losing the focus.</summary>
internal sealed class CryBitsGame : Microsoft.Xna.Framework.Game, IScriptTarget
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
    private InputState InputState
    {
        get => field ?? throw NotInitialized();
        set;
    }

    private ScreenKeys Keys
    {
        get => field ?? throw NotInitialized();
        set;
    }

    private GameInput? _input;

    private GameInput Input
    {
        get => _input ?? throw NotInitialized();
        set => _input = value;
    }

    private ScreenList Screens
    {
        get => field ?? throw NotInitialized();
        set;
    }

    private GumInterface Interface
    {
        get => field ?? throw NotInitialized();
        set;
    }

    private InterfaceIconCache Icons
    {
        get => field ?? throw NotInitialized();
        set;
    }

    private WorldView World
    {
        get => field ?? throw NotInitialized();
        set;
    }

    private GameSounds Sounds
    {
        get => field ?? throw NotInitialized();
        set;
    }

    private static InvalidOperationException NotInitialized() => new("Game is not initialized.");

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
        Screens = new ScreenList(
            _graph.Session,
            _graph.Runtime,
            _graph.World,
            _graph.Player,
            () => _graph.Game.Snapshot,
            optionsStore,
            _graph.Modules.Client
        );
        InputState = new InputState(Screens.Preferences.Current.Bindings);
        if (!hasOptions && _options.Volume != ClientOptions.DefaultMasterVolume)
        {
            Screens.Get<SettingsWindow>().SetMasterVolume(_options.Volume);
        }

        // The compiled bundle carries the game's interface; a game without one loads loose files from its folder.
        var ownUi = Path.Combine(_graph.Game.Root, "ui");
        var interfaceFiles = _graph.Game.UiFiles.IsDefaultOrEmpty
            ? InterfaceFiles.FromFolder(Directory.Exists(ownUi) ? ownUi : Path.Combine(AppContext.BaseDirectory, "ui"))
            : InterfaceFiles.FromBundle(_graph.Game.UiFiles, _graph.Game.Snapshot.Revision);
        interfaceFiles.Mount();
        Icons = new InterfaceIconCache(GraphicsDevice, id => _graph.Game.TryGet(id, out var image) ? image : null);
        Interface = new GumInterface(
            this,
            interfaceFiles,
            Screens.Bindings,
            Icons.Icon,
            _script,
            () => (GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height),
            Screens.Preferences.WindowPositionFor,
            Screens.Preferences.RememberWindowPosition,
            portrait => World.Picture(portrait)
        );
        Keys = new ScreenKeys(Interface, InputState);
        Input = new GameInput(_graph, Screens, Keys);
        World = new WorldView(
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
            Target = () => (Screens.State<PlayerTarget>().Key, Screens.State<PlayerTarget>().Friendly),
            QuestMark = Screens.Get<QuestsWindow>().MarkFor,
        };
        StartSound();
        Screens.Preferences.Changed += ApplyOptions;
        ApplyOptions(Screens.Preferences.Current);
        Interface.Clicked = () => Sounds.Click();
        Show(Screens.Screen);
        if (_options.User is { } user && _options.Password is { } password)
        {
            Screens.Get<MenusWindow>().LogIn(user, password);
        }

        StartAgent();
        base.Initialize();
    }

    private void ApplyOptions(ClientOptions options)
    {
        Sounds.ApplyVolumes(
            options.MasterVolume,
            options.MusicVolume,
            options.SoundVolume,
            options.AmbientVolume,
            options.Mute
        );
        InputState.SetMap(options.Bindings);
        World.ReduceFlashing = options.ReduceFlashing;
        World.LessWeather = options.LessWeather;
        World.LessEffects = options.LessEffects;
        World.ScreenShake = !options.NoScreenShake;
        World.HideSmallNumbers = options.HideSmallNumbers;
        World.Words = Screens.Context.Texts.Local;
    }

    protected override void Update(GameTime gameTime)
    {
        _elapsed += gameTime.ElapsedGameTime.TotalSeconds;
        _graph.Session.Pump();
        Screens.Update();
        ShowScreen();

        if (
            !_entered
            && Screens.Screen is ClientScreen.Characters or ClientScreen.CreateCharacter
            && _options.Character is { } character
        )
        {
            _entered = true;
            Screens.Get<MenusWindow>().Play(character);
        }

        FitInterface();
        ServeAgent(gameTime.ElapsedGameTime.TotalSeconds);
        PlayScript(gameTime.ElapsedGameTime.TotalSeconds);
        GumService.Default.Update(gameTime);
        Interface.Update();

        var keyboard = _script?.Keyboard ?? Keyboard.GetState();
        var pad = GamePad.GetState(PlayerIndex.One);
        InputState.Sample(MonoGameInput.Sample(keyboard, pad));
        Keys.Begin(keyboard, pad);
        if (_window.SwitchFullScreen(Keys.Pressed, Keys.Keyboard.IsKeyDown))
        {
            Keys.End();
            base.Update(gameTime);
            return;
        }

        if (Screens.Screen == ClientScreen.Hud && (IsActive || _script is not null))
        {
            World.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
            Screens.Get<HudWindow>().WatchDanger(CurrentMap());
            if (GumInterface.WorldClick is { } click)
            {
                var parameters = GraphicsDevice.PresentationParameters;
                Input.Click(World.At(click.X, click.Y, parameters.BackBufferWidth, parameters.BackBufferHeight));
            }

            if (GumInterface.WorldSecondaryClick is { } pick)
            {
                var parameters = GraphicsDevice.PresentationParameters;
                Input.SecondaryClick(World.At(pick.X, pick.Y, parameters.BackBufferWidth, parameters.BackBufferHeight));
            }

            Input.ReadPlayKeys(gameTime.ElapsedGameTime.TotalSeconds);
        }
        else if (Screens.Screen == ClientScreen.Hud)
        {
            World.Update(gameTime.ElapsedGameTime.TotalSeconds, _graph.Player.Key);
        }
        else
        {
            Input.ReadMenuKeys();
        }

        if (Screens.Screen == ClientScreen.Hud && CurrentMap() is { } sky)
        {
            World.ClockOffset = _graph.Session.Link.ClockOffset;
            World.TickRate = _graph.Session.Link.TickRate;
            World.UpdateSky(gameTime.ElapsedGameTime.TotalSeconds, sky, _graph.Runtime.ServerTick);
            Screens.Get<HudWindow>().TellTime(World.MinuteOfDay);
        }

        var elapsed = (float)gameTime.ElapsedGameTime.TotalSeconds;
        var activeMap = Screens.Screen == ClientScreen.Hud ? CurrentMap() : null;
        Sounds.Update(
            elapsed,
            activeMap,
            _graph.Player.Key,
            TryLocalPlayerPosition(_graph.Player.Key),
            IsActive,
            Screens.Screen == ClientScreen.Hud
        );
        if (Screens.Screen == ClientScreen.Hud)
        {
            Input.ReadSoundKeys(
                (cue, varyPitch) => Sounds.PlayInputCue(cue, varyPitch),
                Sounds.PlayInputAsset,
                visual => World.ShowSwing(_graph.Player.Key, visual)
            );
        }

        Keys.End();
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        if (Minimised)
        {
            base.Draw(gameTime);
            return;
        }

        var activeMap = Screens.Screen == ClientScreen.Hud ? CurrentMap() : null;
        var minimap = Screens.Get<MinimapWindow>();
        minimap.AttachTexture(
            activeMap is not null ? World.RenderMinimap(activeMap, _graph.Player.Key, minimap, InterfaceScale) : null
        );
        var mapWindow = Screens.Get<MapWindow>();
        mapWindow.AttachTexture(
            activeMap is not null ? World.RenderWholeMap(activeMap, _graph.Player.Key, mapWindow, InterfaceScale) : null
        );

        GraphicsDevice.Clear(new Color(14, 16, 22));
        if (activeMap is { } map)
        {
            World.Draw(map, _graph.Player.Key, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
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
        Interface.Show(screen.ToString());
        Screens.Shown(screen.ToString(), Interface);
        if (screen == ClientScreen.Hud)
        {
            Input.Reset();
            foreach (var window in _options.Open?.Split(',') ?? [])
            {
                if (Screens.Bindings.Actions.TryGetValue("rpg.toggle_" + window, out var toggle))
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
        var scene = Screens.Get<CutsceneWindow>();
        var line = World.SceneLine;
        scene.Speaker = line is { Speaker.IsEmpty: false } ? World.SceneWords(line.Speaker) : string.Empty;
        scene.Line = line is null ? string.Empty : World.SceneWords(line.Text);
        var wanted =
            Screens.Screen == ClientScreen.Hud && scene.IsOpen && Interface.Has(CutsceneScreen)
                ? CutsceneScreen
                : Screens.Screen.ToString();
        if (Interface.ScreenName == wanted)
        {
            return;
        }

        if (wanted == CutsceneScreen)
        {
            Interface.Show(CutsceneScreen);
        }
        else if (Interface.ScreenName == CutsceneScreen && Screens.Screen == ClientScreen.Hud)
        {
            // Back from the scene: the windows are as they were.
            Interface.Show(wanted);
            Screens.Shown(wanted, Interface);
        }
        else
        {
            Show(Screens.Screen);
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

    /// <summary>What every answer line starts with, so other output is not mistaken for one.</summary>
    private const string ReplyMarker = "@agent ";

    private const double SettleSeconds = 0.35;

    private AgentInput? _agent;
    private bool _answering;
    private string? _rejected;
    private double _settled;

    private void StartAgent()
    {
        if (!_options.Agent)
        {
            return;
        }

        _agent = AgentInput.Start(Console.In);
    }

    private void ServeAgent(double seconds)
    {
        if (_agent is null || _script is null)
        {
            return;
        }

        // Checked before the running command: a long wait must not keep an abandoned window open.
        if (_agent.Closed)
        {
            Exit();
            return;
        }

        if (_answering)
        {
            _settled = _script.Idle ? _settled + seconds : 0;
            if (_settled >= SettleSeconds)
            {
                Answer(_rejected ?? _script.Failure ?? _captureFailure);
                _answering = false;
            }

            return;
        }

        if (!_agent.TryTake(out var request))
        {
            return;
        }

        _answering = true;
        _settled = 0;
        _rejected = null;
        _captureFailure = null;
        try
        {
            if (request != "look")
            {
                _script.Add(request);
            }
        }
        catch (FormatException exception)
        {
            _rejected = exception.Message;
        }
    }

    private void Answer(string? failure)
    {
        var width = GraphicsDevice.Viewport.Width;
        var height = GraphicsDevice.Viewport.Height;
        var nodes = Interface.Inspect(InterfaceScale);
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"screen {Interface.ScreenName}, window {width}x{height}")
            .AppendLine();
        DescribeWorld(text);
        text.AppendLine("interface:").Append(UiReport.Describe(nodes));
        var problems = UiReport.Problems(nodes, width, height);
        if (problems.Count > 0)
        {
            text.AppendLine("layout problems:");
            foreach (var problem in problems)
            {
                text.Append("  ").AppendLine(problem);
            }
        }

        var reply = new JsonObject { ["error"] = failure, ["text"] = text.ToString() };
        Console.Out.WriteLine(ReplyMarker + reply.ToJsonString());
        Console.Out.Flush();
    }

    private void DescribeWorld(StringBuilder text)
    {
        if (Screens.Screen != ClientScreen.Hud || Screens.Player is not { } self)
        {
            return;
        }

        var tile = self.Position.Tile;
        text.Append(
                CultureInfo.InvariantCulture,
                $"you are at tile {tile.X},{tile.Y} with {self.Vitals.Hp}/{self.Vitals.MaxHp} hp"
            )
            .AppendLine();
        var content = _graph.Game.Snapshot;
        foreach (
            var entity in _graph
                .World.Entities.Where(entity => entity.Key != self.Key)
                .OrderBy(entity =>
                    Math.Abs(entity.Position.Tile.X - tile.X) + Math.Abs(entity.Position.Tile.Y - tile.Y)
                )
                .Take(15)
        )
        {
            var name =
                entity.Npc is { } npc && content.Definitions.Npcs.TryGet(npc, out var definition)
                    ? content.Localization.Get(definition.Name)
                : entity.GroundItem is { } ground && content.Definitions.Items.TryGet(ground.Item, out var item)
                    ? content.Localization.Get(item.Name)
                : entity.Profile?.Name ?? entity.Kind.ToString();
            text.Append(
                    CultureInfo.InvariantCulture,
                    $"  {entity.Kind} {name}: {entity.Position.Tile.X - tile.X} right, {entity.Position.Tile.Y - tile.Y} down"
                )
                .AppendLine();
        }
    }

    protected override void UnloadContent()
    {
        Icons.Dispose();
        Sounds.Dispose();
        World.Dispose();
        base.UnloadContent();
    }

    private void StartSound()
    {
        var own = Path.Combine(_graph.Game.Root, "audio");
        Sounds = new GameSounds(
            Directory.Exists(own) ? own : Path.Combine(AppContext.BaseDirectory, "audio"),
            _options.Volume,
            id => _graph.Game.TryGetAudio(id, out var bytes) ? bytes : null,
            _graph.Runtime.Events,
            World,
            _graph.World,
            () => _graph.Game.Snapshot,
            _graph.Modules.Client.Cue
        );
    }

    // The sounds marked on animation steps; an empty one is the step sound of the map.
    private WorldPosition? TryLocalPlayerPosition(EntityKey self)
    {
        if (_graph.Runtime.Prediction is { } prediction)
        {
            return prediction.RenderWorldPosition;
        }

        return _graph.World.TryGet(self, out var entity) ? entity.Position.World : null;
    }

    private readonly ScriptPlayer? _script;
    private string? _scriptShot;
    private int _lastCanvasWidth;
    private int _lastCanvasHeight;
    private int _lastInterfaceScale;

    private string? _captureFailure;

    /// <summary>Why the script or a screenshot failed, or <see langword="null"/>.</summary>
    public string? ScriptFailure => _script?.Failure ?? _captureFailure;

    // Nothing can be drawn into a window of no size, which some systems report while minimised.
    private bool Minimised => Window.ClientBounds.Width <= 0 || Window.ClientBounds.Height <= 0;

    // Keys released while another program has the focus are never seen, so the character stops here.
    protected override void OnDeactivated(object sender, EventArgs args)
    {
        if (_script is null)
        {
            _input?.Stand();
        }

        base.OnDeactivated(sender, args);
    }

    private int InterfaceScale =>
        Display.InterfaceScale(
            GraphicsDevice.Viewport.Width,
            GraphicsDevice.Viewport.Height,
            Screens.Preferences.Current.InterfaceScale
        );

    string IScriptTarget.ScreenName => Interface.ScreenName;

    Point? IScriptTarget.Locate(string name, int? index)
    {
        if (Interface.Find(name, index) is not { } element)
        {
            return null;
        }

        var scale = InterfaceScale;
        return new Point(
            (int)((element.AbsoluteLeft + (element.AbsoluteWidth / 2)) * scale),
            (int)((element.AbsoluteTop + (element.AbsoluteHeight / 2)) * scale)
        );
    }

    string? IScriptTarget.TextOf(string name) => Interface.TextOf(name);

    void IScriptTarget.Screenshot(string path) => _scriptShot = path;

    void IScriptTarget.Resize(int width, int height)
    {
        _graphics.PreferredBackBufferWidth = width;
        _graphics.PreferredBackBufferHeight = height;
        _graphics.ApplyChanges();
        FitInterface();
    }

    private void PlayScript(double seconds)
    {
        _script?.Step(seconds, this);

        // A screenshot asked for by the last lines is written before the window closes.
        if (_script is { Finished: true } && _scriptShot is null)
        {
            Exit();
        }
    }

    private void CaptureForScript()
    {
        if (_scriptShot is { } path)
        {
            _scriptShot = null;
            Capture(path);
        }
    }

    // Whole-number zoom keeps font and frame pixels square at every window size.
    private void FitInterface()
    {
        var viewportWidth = GraphicsDevice.Viewport.Width;
        var viewportHeight = GraphicsDevice.Viewport.Height;
        var scale = Display.InterfaceScale(viewportWidth, viewportHeight, Screens.Preferences.Current.InterfaceScale);
        var canvasWidth = viewportWidth / scale;
        var canvasHeight = viewportHeight / scale;
        GumService.Default.Renderer.Camera.Zoom = scale;
        GraphicalUiElement.CanvasWidth = canvasWidth;
        GraphicalUiElement.CanvasHeight = canvasHeight;
        if (canvasWidth != _lastCanvasWidth || canvasHeight != _lastCanvasHeight || scale != _lastInterfaceScale)
        {
            _lastCanvasWidth = canvasWidth;
            _lastCanvasHeight = canvasHeight;
            _lastInterfaceScale = scale;
            Interface.RefreshLayout();
        }
    }
}
