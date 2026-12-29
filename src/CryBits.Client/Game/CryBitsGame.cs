using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CryBits.Client.Audio;
using CryBits.Client.Combat;
using CryBits.Client.Cutscenes;
using CryBits.Client.Dialogues;
using CryBits.Client.Events;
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
using CryBits.Client.Spells;
using CryBits.Client.Startup;
using CryBits.Client.World;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Spells;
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
    private InterfaceIconCache _icons = null!;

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
        _icons = new InterfaceIconCache(GraphicsDevice, id => _graph.Game.TryGet(id, out var image) ? image : null);
        _interface = new GumInterface(
            this,
            interfaceFiles,
            _screens.Bindings,
            _icons.Icon,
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
        var nodes = _interface.Inspect(InterfaceScale);
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"screen {_interface.ScreenName}, window {width}x{height}")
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
        if (_screens.Screen != ClientScreen.Hud || _screens.Player is not { } self)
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
        _icons.Dispose();
        _sound.Dispose();
        _world.Dispose();
        base.UnloadContent();
    }

    [SuppressMessage(
        "Usage",
        "CA2213:Disposable fields should be disposed",
        Justification = "Disposed in CryBitsGame.UnloadContent."
    )]
    private SoundBoard _sound = null!;
    private ClientEventReader _heard = null!;
    private readonly StepTracker _steps = new();
    private readonly List<(float Wait, AssetId Sound, EntityKey Subject, WorldPosition At)> _effectSounds = [];
    private readonly List<(float Wait, ClientEvent Raised, string Cue)> _blows = [];
    private readonly HashSet<EntityKey> _groundSeen = [];
    private bool _groundSeenReady;

    // What an event put in place of the map's own music; it lasts while the player stays on that map.
    private AssetId? _eventMusic;
    private MapId _musicMap;

    private AssetId? MusicFor(MapContent? map)
    {
        var here = map?.Definition.Id ?? default;
        if (here != _musicMap)
        {
            _musicMap = here;
            _eventMusic = null;
        }

        return map is null ? null : _world.SceneMusic ?? _eventMusic ?? map.Definition.Environment.Music;
    }

    private void StartSound()
    {
        var own = Path.Combine(_graph.Game.Root, "audio");
        _sound = new SoundBoard(
            Directory.Exists(own) ? own : Path.Combine(AppContext.BaseDirectory, "audio"),
            _options.Volume,
            id => _graph.Game.TryGetAudio(id, out var bytes) ? bytes : null
        );
        _heard = _graph.Runtime.Events.Subscribe();
    }

    private void Hear(float elapsed, MapContent? map)
    {
        _sound.SetActive(IsActive);

        var self = _graph.Player.Key;
        var listener = TryLocalPlayerPosition(self);

        while (_heard.TryRead(out var raised))
        {
            if (raised is EventCueRaised eventCue)
            {
                if (eventCue.Subject == self)
                {
                    switch (eventCue.CueCommand(_graph.Game.Snapshot))
                    {
                        case SoundCommand played:
                            _sound.PlayAsset(played.Sound);
                            break;
                        case MusicCommand music:
                            _eventMusic = music.Music.IsEmpty ? null : music.Music;
                            break;
                    }
                }

                continue;
            }

            if (raised is SoundRaised asked)
            {
                _sound.PlayAsset(asked.Sound);
                continue;
            }

            if (raised is VisualCueRaised visualCue)
            {
                if (visualCue.Swing && visualCue.Subject == self)
                {
                    continue;
                }

                if (
                    _graph.Game.Snapshot.Definitions.VisualEffects.TryGet(visualCue.Visual, out var effect)
                    && effect.Sound is { } effectSound
                )
                {
                    var due = (effect.SoundDelayMs / 1000f) + (float)_world.HitDelaySeconds(visualCue);
                    _effectSounds.Add((due, effectSound, visualCue.Subject, visualCue.At));
                }

                continue;
            }

            if (raised is ReplicaResetRaised)
            {
                _effectSounds.Clear();
                _blows.Clear();
                _eventMusic = null;
            }

            if (raised is SpellRaised spell)
            {
                HearSpell(spell, self, listener);
                continue;
            }

            var cue = SoundBoard.Cue(raised, self);
            if (cue is null)
            {
                continue;
            }

            // A marked blow is heard when it lands, not when the swing starts.
            if (_world.HitDelaySeconds(raised) is > 0 and var wait)
            {
                _blows.Add(((float)wait, raised, cue));
                continue;
            }

            PlayCue(raised, cue, self, listener);
        }

        for (var index = 0; index < _blows.Count; index++)
        {
            var (wait, raised, cue) = _blows[index];
            if (wait > elapsed)
            {
                _blows[index] = (wait - elapsed, raised, cue);
                continue;
            }

            _blows.RemoveAt(index--);
            PlayCue(raised, cue, self, listener);
        }

        foreach (var sound in _world.SceneSounds)
        {
            _sound.PlayAsset(sound);
        }

        _world.SceneSounds.Clear();
        PlayMarkSounds(self, listener, map);
        PlayEffectSounds(elapsed, self, listener);

        TrackGroundItemSounds(listener);

        if (_screens.Screen == ClientScreen.Hud && map is not null)
        {
            if (
                listener is { } at
                && _steps.Advance(map.Definition.Id, at.X, at.Y)
                && map.Definition.Environment.StepSound is { } stepSound
                && !_world.HasOwnSteps(self)
            )
            {
                _sound.PlayAsset(stepSound, volume: 0.55f, varyPitch: true);
            }

            if (_world.TakeThunder() && _world.Weather?.Thunder is { } thunder)
            {
                _sound.PlayAsset(thunder, varyPitch: true, ambientChannel: true);
            }

            _sound.Ambient(
                map.Definition.Environment.AmbientSound,
                _world.Weather?.Sound,
                _world.WeatherAmount,
                elapsed
            );
        }
        else
        {
            _steps.Reset();
            _sound.Ambient(null, null, 0f, elapsed);
        }

        // Keys answer at once, before the server does.
        if (_screens.Screen == ClientScreen.Hud)
        {
            _input.ReadSoundKeys(
                (cue, varyPitch) => _sound.Play(cue, varyPitch: varyPitch),
                asset => _sound.PlayAsset(asset, varyPitch: true),
                visual => _world.ShowSwing(_graph.Player.Key, visual)
            );
        }
    }

    private void PlayCue(in ClientEvent raised, string cue, EntityKey self, WorldPosition? listener)
    {
        var varyPitch = cue is "hit" or "hurt" or "kill";
        if (
            raised.Subject != self
            && raised.Target != self
            && listener is { } ears
            && _graph.World.TryGet(raised.Subject, out var source)
        )
        {
            SpatialAudio.Attenuate(
                source.Position.World.X,
                source.Position.World.Y,
                ears.X,
                ears.Y,
                out var volume,
                out var pan
            );
            _sound.Play(cue, volume, pan, varyPitch);
        }
        else
        {
            _sound.Play(cue, varyPitch: varyPitch);
        }
    }

    // The sounds marked on animation steps; an empty one is the step sound of the map.
    private void PlayMarkSounds(EntityKey self, WorldPosition? listener, MapContent? map)
    {
        foreach (var mark in _world.MarkSounds)
        {
            if (mark.Wait > 0)
            {
                _effectSounds.Add((mark.Wait, mark.Sound, mark.Subject, mark.At));
                continue;
            }

            var step = mark.Sound.IsEmpty;
            if ((step ? map?.Definition.Environment.StepSound : mark.Sound) is not { } sound)
            {
                continue;
            }

            var volume = step ? 0.55f : 1f;
            if (mark.Subject != self && listener is { } ears)
            {
                SpatialAudio.Attenuate(mark.At.X, mark.At.Y, ears.X, ears.Y, out var far, out var pan);
                _sound.PlayAsset(sound, volume * far, pan, varyPitch: true);
            }
            else
            {
                _sound.PlayAsset(sound, volume, varyPitch: true);
            }
        }

        _world.MarkSounds.Clear();
    }

    private void HearSpell(in SpellRaised raised, EntityKey self, WorldPosition? listener)
    {
        if (
            raised.Kind != SpellEventKind.Cast
            || !_graph.Game.Snapshot.Definitions.Spells.TryGet(
                new ContentId<SpellDefinition>(raised.SpellId),
                out var spell
            )
            || spell.CastSound.IsEmpty
        )
        {
            return;
        }

        if (raised.Subject != self && listener is { } ears && _graph.World.TryGet(raised.Subject, out var source))
        {
            SpatialAudio.Attenuate(
                source.Position.World.X,
                source.Position.World.Y,
                ears.X,
                ears.Y,
                out var volume,
                out var pan
            );
            _sound.PlayAsset(spell.CastSound, volume, pan, varyPitch: true);
        }
        else
        {
            _sound.PlayAsset(spell.CastSound, varyPitch: true);
        }
    }

    private void PlayEffectSounds(float elapsed, EntityKey self, WorldPosition? listener)
    {
        for (var index = _effectSounds.Count - 1; index >= 0; index--)
        {
            var (wait, asset, subject, at) = _effectSounds[index];
            if (wait > elapsed)
            {
                _effectSounds[index] = (wait - elapsed, asset, subject, at);
                continue;
            }

            _effectSounds.RemoveAt(index);
            if (subject != self && listener is { } ears)
            {
                SpatialAudio.Attenuate(at.X, at.Y, ears.X, ears.Y, out var volume, out var pan);
                _sound.PlayAsset(asset, volume, pan, varyPitch: true);
            }
            else
            {
                _sound.PlayAsset(asset, varyPitch: true);
            }
        }
    }

    private WorldPosition? TryLocalPlayerPosition(EntityKey self)
    {
        if (_graph.Runtime.Prediction is { } prediction)
        {
            return prediction.RenderWorldPosition;
        }

        return _graph.World.TryGet(self, out var entity) ? entity.Position.World : null;
    }

    private void TrackGroundItemSounds(WorldPosition? listener)
    {
        var present = new HashSet<EntityKey>();
        var definitions = _graph.Game.Snapshot.Definitions;
        foreach (var entity in _graph.World.Entities)
        {
            if (entity.GroundItem is not { } ground)
            {
                continue;
            }

            present.Add(entity.Key);
            if (!_groundSeenReady || !_groundSeen.Add(entity.Key))
            {
                continue;
            }

            if (
                definitions.Items.TryGet(ground.Item, out var item)
                && RarityFeedback.DropSound(definitions, item) is { } sound
            )
            {
                if (listener is { } ears)
                {
                    SpatialAudio.Attenuate(
                        entity.Position.World.X,
                        entity.Position.World.Y,
                        ears.X,
                        ears.Y,
                        out var volume,
                        out var pan
                    );
                    _sound.PlayAsset(sound, volume, pan, varyPitch: true);
                }
                else
                {
                    _sound.PlayAsset(sound, varyPitch: true);
                }
            }
        }

        _groundSeenReady = true;
        _groundSeen.IntersectWith(present);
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
            _screens.Preferences.Current.InterfaceScale
        );

    string IScriptTarget.ScreenName => _interface.ScreenName;

    Point? IScriptTarget.Locate(string name, int? index)
    {
        if (_interface.Find(name, index) is not { } element)
        {
            return null;
        }

        var scale = InterfaceScale;
        return new Point(
            (int)((element.AbsoluteLeft + (element.AbsoluteWidth / 2)) * scale),
            (int)((element.AbsoluteTop + (element.AbsoluteHeight / 2)) * scale)
        );
    }

    string? IScriptTarget.TextOf(string name) => _interface.TextOf(name);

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
        var scale = Display.InterfaceScale(viewportWidth, viewportHeight, _screens.Preferences.Current.InterfaceScale);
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
            _interface.RefreshLayout();
        }
    }
}
