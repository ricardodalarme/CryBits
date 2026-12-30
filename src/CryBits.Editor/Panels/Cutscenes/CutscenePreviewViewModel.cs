using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Rendering;
using CryBits.Editor.Skia;
using CryBits.Editor.Ui.Controls;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Cutscenes;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;
using CryBits.Rendering.Views;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Panels.Cutscenes;

/// <summary>
/// The time line of the cutscene being edited and a picture of any moment of it, on one of the game's maps.
/// The buttons under it move the selected step to the moment shown; the rows of the form say the rest.
/// </summary>
public sealed class CutscenePreviewViewModel : ViewModelBase, IMapCanvasSource
{
    // The game shows this many tiles across at its usual size.
    private const int TilesAcross = 20;

    // Ages of animations count back from the clock, so it starts well after zero.
    private const ulong ClockStart = 100_000;

    private readonly Func<(ContentSnapshot? Game, DefinitionForm? Form)> _read;
    private readonly EditorAssetImageSource _images;
    private ContentSnapshot? _game;
    private SceneBuilder? _scenes;
    private DefinitionForm? _form;
    private CutsceneDefinition? _scene;
    private IReadOnlyList<MapContent> _maps = [];
    private int _map = -1;
    private int _selected = -1;
    private double _time;

    internal CutscenePreviewViewModel(
        Func<(ContentSnapshot? Game, DefinitionForm? Form)> read,
        EditorAssetImageSource images
    )
    {
        _read = read;
        _images = images;
        ChangeCommand = new RelayCommand<TimelineChange>(change =>
            Retime((int)change.Clip.Tag!, CutsceneTimeline.Ticks(change.Start), CutsceneTimeline.Ticks(change.Length))
        );
        StartHereCommand = new RelayCommand(() => Retime(starts: true), () => _selected >= 0);
        EndHereCommand = new RelayCommand(() => Retime(starts: false), () => _selected >= 0);
    }

    /// <inheritdoc />
    public event EventHandler? FrameInvalidated;

    /// <inheritdoc />
    public SkiaMapRenderer Renderer =>
        field ??= new SkiaMapRenderer(new SkiaImageCache(_images, new SkiaImageFactory()), FontAtlasCatalog.Empty);

    /// <summary>Writes a dragged step's new time.</summary>
    public RelayCommand<TimelineChange> ChangeCommand { get; }

    /// <summary>Makes the selected step start at the moment shown.</summary>
    public RelayCommand StartHereCommand { get; }

    /// <summary>The step the buttons act on, or -1.</summary>
    public int SelectedStep
    {
        get => _selected;
        set
        {
            if (value != _selected && _scene is { } scene && value >= 0 && value < scene.Steps.Length)
            {
                Select(value);
            }
        }
    }

    /// <summary>The menu that adds a step, offered next to the transport.</summary>
    internal AddMenuViewModel? AddStep
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Makes the selected step end at the moment shown.</summary>
    public RelayCommand EndHereCommand { get; }

    /// <summary>Whether it is playing. Playing from the end starts over.</summary>
    public bool IsPlaying
    {
        get;
        set
        {
            if (value != field)
            {
                if (value && _time >= Length)
                {
                    Show(0);
                }

                field = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Whether it starts over when it ends.</summary>
    public bool IsLooping
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The moment shown, in ticks. Setting it stops there.</summary>
    public double Time
    {
        get => Math.Min(_time, Length);
        set
        {
            // The slider also writes back what it was just given.
            if (Math.Abs(value - Time) >= 0.5)
            {
                IsPlaying = false;
                Show(value);
            }
        }
    }

    /// <summary>How long the time line is, in ticks: a little more than the scene, so it can grow.</summary>
    public int Length => Math.Min(CutsceneDefinition.MaxTicks, (_scene?.Length() ?? 0) + CutsceneStage.TicksPerSecond);

    /// <summary>The moment shown, as the time line has it.</summary>
    public TimeSpan Position
    {
        get => CutsceneTimeline.Time(Time);
        set => Time = value.TotalSeconds * CutsceneStage.TicksPerSecond;
    }

    /// <summary>The length of the time line.</summary>
    public TimeSpan Duration => CutsceneTimeline.Time(Length);

    /// <summary>How long the scene itself takes, in words.</summary>
    public string LengthText =>
        FormattableString.Invariant(
            $"The scene takes {(_scene?.Length() ?? 0) / (double)CutsceneStage.TicksPerSecond:0.0} s"
        );

    /// <summary>The maps the scene can be shown on.</summary>
    public IReadOnlyList<string> Maps { get; private set; } = [];

    /// <summary>The map it is shown on, as a place in <see cref="Maps"/>.</summary>
    public int MapIndex
    {
        get => _map;
        set
        {
            // A list being rebuilt reports no choice for a moment.
            if (value >= 0 && SetProperty(ref _map, value))
            {
                Invalidate();
            }
        }
    }

    /// <summary>The steps, in their own order.</summary>
    public IReadOnlyList<TimelineClip> Steps { get; private set; } = [];

    /// <summary>The steps laid out on tracks.</summary>
    public IReadOnlyList<TimelineTrack> Tracks { get; private set; } = [];

    /// <summary>The selected step on the time line; choosing one goes to its start.</summary>
    public TimelineClip? SelectedClip
    {
        get => _selected >= 0 && _selected < Steps.Count ? Steps[_selected] : null;
        set
        {
            // No choice is reported while the tracks are rebuilt.
            if (value?.Tag is int index)
            {
                SelectedStep = index;
            }
        }
    }

    /// <summary>The large words shown now.</summary>
    public string Heading { get; private set; } = string.Empty;

    /// <summary>The words under them.</summary>
    public string Subtitle { get; private set; } = string.Empty;

    /// <summary>The line said now, with who says it.</summary>
    public string Line { get; private set; } = string.Empty;

    /// <summary>What is heard now, which the preview does not play.</summary>
    public string Heard { get; private set; } = string.Empty;

    /// <summary>Takes up changes to the scene and moves time on.</summary>
    /// <param name="seconds">Time since the last call.</param>
    public void Advance(double seconds)
    {
        var (game, form) = _read();
        var scene = form?.Record as CutsceneDefinition;
        if (!ReferenceEquals(scene, _scene) || !ReferenceEquals(game, _game))
        {
            var another = scene?.Id != _scene?.Id;
            if (!ReferenceEquals(game, _game))
            {
                _scenes = null;
            }

            (_game, _form, _scene) = (game, form, scene);
            if (another)
            {
                _selected = -1;
                _time = 0;
                IsPlaying = false;
            }

            ListMaps(another);
            Describe();
            Show(_time);
            return;
        }

        if (_scene is null || !IsPlaying)
        {
            return;
        }

        var next = _time + (Math.Max(0, seconds) * CutsceneStage.TicksPerSecond);
        if (next >= _scene.Length())
        {
            next = _scene.Length();
            if (IsLooping && next > 0)
            {
                next = 0;
            }
            else
            {
                IsPlaying = false;
            }
        }

        Show(next);
    }

    /// <inheritdoc />
    public MapCanvasFrame? BuildFrame(int width, int height)
    {
        if (
            _game is not { } game
            || _scene is not { } scene
            || width <= 0
            || height <= 0
            || _map < 0
            || _map >= _maps.Count
        )
        {
            return null;
        }

        var map = _maps[_map];
        var tile = WorldUnits.PerTile;
        var tileSize = game.Rules.TileSize;
        var ticks = Time;
        var actors = CutsceneStage.Actors(scene, ticks);

        var watcher = Watcher(map, scene);
        var focus = CutsceneStage.Camera(scene, ticks, watcher, step => Nearest(map, step.Npc, watcher));
        var numerator = width * (int)Math.Round(CutsceneStage.Zoom(scene, ticks));
        var denominator = TilesAcross * tile * 100;
        var (shakeX, shakeY) = CutsceneStage.Shake(scene, ticks);
        var pixel = Math.Max(1, tile / Math.Max(1, tileSize));
        var camera = new CameraView(
            focus.X - (int)((long)width * denominator / numerator / 2) + (shakeX * pixel),
            focus.Y - (int)((long)height * denominator / numerator / 2) + (shakeY * pixel),
            numerator,
            denominator,
            width,
            height
        );

        var (puppets, cues) = Cast(game, map, watcher, actors, Clock(ticks));
        _scenes ??= new SceneBuilder(new MapSceneBuilder(game.Assets, tileSize), game.Assets, game.Definitions);
        var frame = _scenes.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = game.Revision,
                Camera = camera,
                Puppets = puppets,
                AnimationTick = Clock(ticks),
                AnimationCue = entity => cues.GetValueOrDefault(entity.Key),
            }
        );

        var builder = new DrawListBuilder();
        builder.AddRange(frame.DrawList);
        builder.Add(new SetCamera(new CameraView(0, 0, 1, 1, width, height)));
        CutsceneStage.AddCurtains(
            builder,
            scene,
            ticks,
            width,
            height,
            id => game.Assets.TryGet(id, out var image) ? (image.Width, image.Height) : null,
            Math.Max(1, width / (TilesAcross * tileSize))
        );
        return new MapCanvasFrame(builder.Build(), camera, game.Revision, []);
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY) { }

    /// <inheritdoc />
    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke) => false;

    /// <inheritdoc />
    public void PanByScreen(int deltaX, int deltaY) { }

    /// <inheritdoc />
    public void ZoomAt(int screenX, int screenY, int direction) { }

    private static ulong Clock(double ticks) =>
        ClockStart + (ulong)(ticks * TickRate.DefaultHertz / CutsceneStage.TicksPerSecond);

    private static WorldPosition Centre(TilePosition tile) => tile.ToWorldCenter();

    // Where the player would stand: where the scene ends, else a start of the map.
    private static WorldPosition Watcher(MapContent map, CutsceneDefinition scene)
    {
        if (scene.EndsAt is { } end)
        {
            return Centre(end);
        }

        if (map.Definition.Spawns is [var spawn, ..])
        {
            return Centre(spawn.Position);
        }

        var bounds = map.Definition.Bounds;
        return Centre(new TilePosition(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2)));
    }

    private static WorldPosition? Nearest(MapContent map, ContentId<NpcDefinition> npc, WorldPosition from) =>
        map
            .Definition.Npcs.Where(placed => placed.Npc == npc)
            .Select(static placed => Centre(placed.Position))
            .OrderBy(at => at.DistanceSquared(from))
            .Select(static at => (WorldPosition?)at)
            .FirstOrDefault();

    // The map's creatures where they are placed, the watcher, and the actors.
    private static (List<RenderActor> Puppets, Dictionary<EntityKey, CharacterAnimationCue> Cues) Cast(
        ContentSnapshot game,
        MapContent map,
        WorldPosition watcher,
        IReadOnlyList<ActorPose> actors,
        ulong clock
    )
    {
        var puppets = new List<RenderActor>();
        var cues = new Dictionary<EntityKey, CharacterAnimationCue>();
        var replaced = actors
            .Where(static actor => actor.Replaces && !actor.Npc.IsEmpty)
            .Select(static actor => actor.Npc)
            .ToHashSet();
        var number = 0;

        // The same puppet has the same key every frame, so those on one row keep their order.
        EntityKey Key() => new(new Guid(++number, 0, 0, new byte[8]));

        foreach (var placed in map.Definition.Npcs)
        {
            var key = Key();
            if (!replaced.Contains(placed.Npc) && game.Definitions.Npcs.TryGet(placed.Npc, out var npc))
            {
                puppets.Add(RenderActor.NpcPuppet(key, npc, Centre(placed.Position), Direction.Down));
            }
        }

        var hero = game.Definitions.Classes.Items.FirstOrDefault();
        RenderActor Hero(EntityKey key, WorldPosition at, Direction facing, bool walking, long walked = 0) =>
            new()
            {
                Key = key,
                Kind = EntityKind.Player,
                Position = new PositionView(at.ToTile(), at, facing),
                Movement = new MovementView(0, MovementPace.Walk, walking),
                Appearance = new AppearanceView(hero!.Sprite, 0, 0, 0, 0),
                Walked = walked,
            };

        if (hero is not null && !actors.Any(static actor => actor.Npc.IsEmpty))
        {
            puppets.Add(Hero(Key(), watcher, Direction.Up, false));
        }

        foreach (var actor in actors)
        {
            var key = Key();
            if (actor.Npc.IsEmpty)
            {
                if (hero is null)
                {
                    continue;
                }

                puppets.Add(Hero(key, actor.At, actor.Facing, actor.Walking, actor.Walked));
            }
            else
            {
                if (!game.Definitions.Npcs.TryGet(actor.Npc, out var npc))
                {
                    continue;
                }

                puppets.Add(RenderActor.NpcPuppet(key, npc, actor.At, actor.Facing, actor.Walking, actor.Walked));
            }

            if (CutsceneStage.Cue(actor, clock, TickRate.DefaultHertz) is { } cue)
            {
                cues[key] = cue;
            }
        }

        return (puppets, cues);
    }

    // A scene names no map: the one where its creatures live is the likely one.
    private void ListMaps(bool choose)
    {
        var chosen = _map >= 0 && _map < _maps.Count ? _maps[_map].Definition.Id : default;
        _maps = _game is null ? [] : [.. _game.Maps.Items];
        Maps =
        [
            .. _maps.Select(map =>
                DefinitionLabel.For(map.Definition.Id.Value, map.Definition.Name, _game!.Localization)
            ),
        ];
        OnPropertyChanged(nameof(Maps));

        var index = _maps.ToList().FindIndex(map => map.Definition.Id == chosen);
        if (choose || index < 0)
        {
            var wanted = _scene
                ?.Steps.Select(static step =>
                    step switch
                    {
                        AppearStep appear => appear.Npc,
                        CameraStep camera => camera.Npc,
                        _ => default,
                    }
                )
                .FirstOrDefault(static npc => !npc.IsEmpty)
                ?? default;
            var home = _maps.ToList().FindIndex(map => map.Definition.Npcs.Any(placed => placed.Npc == wanted));
            var start = _game?.Definitions.Classes.Items.FirstOrDefault()?.StartMap;
            index =
                home >= 0
                    ? home
                    : Math.Max(_maps.ToList().FindIndex(map => map.Definition.Id == start), _maps.Count > 0 ? 0 : -1);
        }

        _map = index;
        OnPropertyChanged(nameof(MapIndex));
    }

    private void Show(double ticks)
    {
        _time = Math.Clamp(ticks, 0, Length);
        var now = Time;
        var title = _scene
            ?.Steps.OfType<TitleStep>()
            .LastOrDefault(step => step.At <= now && now < step.At + step.Duration);
        var line = _scene is null ? null : CutsceneStage.Line(_scene, now);
        Heading = title is null ? string.Empty : Words(title.Text);
        Subtitle = title is null ? string.Empty : Words(title.Subtitle);
        var speaker = line is null ? string.Empty : Words(line.Speaker);
        Line =
            line is null ? string.Empty
            : speaker.Length > 0 ? speaker + ": " + Words(line.Text)
            : Words(line.Text);
        Heard =
            _scene is not null
            && _scene.Steps.Any(step =>
                step is SoundStep or MusicStep
                && step.At <= now
                && now < step.At + Math.Max(step.Duration, CutsceneStage.TicksPerSecond)
            )
                ? "♪ Sound plays here in the game."
                : string.Empty;
        OnPropertyChanged(nameof(Time));
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(Line));
        OnPropertyChanged(nameof(Heard));
        Invalidate();
    }

    private string Words(LocalizationKey key) =>
        _game is null || key.IsEmpty
            ? string.Empty
            : GameText.Read(_game.Localization, key).Replace("{name}", "Player", StringComparison.Ordinal);

    private void Describe()
    {
        var steps = _scene?.Steps ?? [];
        if (_selected >= steps.Length)
        {
            _selected = -1;
        }

        Steps = CutsceneTimeline.Clips(steps, Words, id => _images.NameOf(id) ?? "Missing file", NpcName);
        Tracks = CutsceneTimeline.Tracks(steps, Steps);
        OnPropertyChanged(nameof(Length));
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(LengthText));
        OnPropertyChanged(nameof(Steps));
        // The choice goes first, so the rebuilt tracks do not bring back the old one.
        OnPropertyChanged(nameof(SelectedClip));
        OnPropertyChanged(nameof(Tracks));
        OnPropertyChanged(nameof(Position));
        StartHereCommand.RaiseCanExecuteChanged();
        EndHereCommand.RaiseCanExecuteChanged();
    }

    private string NpcName(CutsceneStep step) =>
        _game is not null && step is CameraStep { Npc: var id } && _game.Definitions.Npcs.TryGet(id, out var npc)
            ? DefinitionLabel.For(id.Value, npc.Name, _game.Localization)
            : "Creature";

    private void Select(int index)
    {
        _selected = index;
        IsPlaying = false;
        Describe();
        Show(_scene!.Steps[index].At);
        OnPropertyChanged(nameof(SelectedStep));
    }

    private void Retime(bool starts)
    {
        if (_scene is null || _selected < 0 || _selected >= _scene.Steps.Length)
        {
            return;
        }

        var step = _scene.Steps[_selected];
        var moment = (int)Math.Round(Time);
        if (starts)
        {
            Retime(_selected, moment, step.Duration);
        }
        else
        {
            Retime(_selected, step.At, Math.Max(0, moment - step.At));
        }
    }

    // The form owns the scene: changing its rows stages the same edit typing them would, as one step to undo.
    private void Retime(int index, int at, int duration)
    {
        if (_form is not { } form || _scene is null || index >= _scene.Steps.Length)
        {
            return;
        }

        if (index != _selected)
        {
            _selected = index;
            OnPropertyChanged(nameof(SelectedStep));
            OnPropertyChanged(nameof(SelectedClip));
        }

        // A step dragged by its start may not reach past the longest scene.
        duration = Math.Min(duration, CutsceneDefinition.MaxTicks - at);
        FormRows.Set(form, "Steps", index, ("At", at), ("Duration", duration));
    }

    private void Invalidate() => FrameInvalidated?.Invoke(this, EventArgs.Empty);
}
