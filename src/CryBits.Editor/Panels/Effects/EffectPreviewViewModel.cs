using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Tools;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Rendering;
using CryBits.Editor.Skia;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Map;
using CryBits.Rendering.Text;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Panels.Effects;

/// <summary>
/// The live preview of the effect being edited: it plays by itself, starts over after every change, and
/// shows how heavy the effect is, its parts in time and who uses it. It changes nothing.
/// </summary>
public sealed class EffectPreviewViewModel : ViewModelBase, IMapCanvasSource
{
    private const int GapMs = 400;

    private readonly Func<(ContentSnapshot? Game, VisualEffectDefinition? Effect)> _read;
    private readonly EditorAssetImageSource _images;
    private readonly FlashGate _gate = new();
    private MapSceneBuilder? _maps;
    private AssetCatalog? _mapsOf;
    private ContentSnapshot? _game;
    private VisualEffectDefinition? _effect;
    private bool _mayFlash;
    private bool _scrubbed;
    private bool _playing = true;
    private string? _chosen;
    private double _time;
    private int _zoom = 3;

    internal EffectPreviewViewModel(
        Func<(ContentSnapshot? Game, VisualEffectDefinition? Effect)> read,
        EditorAssetImageSource images
    )
    {
        _read = read;
        _images = images;
        ChangeCommand = new RelayCommand<TimelineChange>(change =>
            ((EffectClip)change.Clip.Tag!).Commit?.Invoke(
                (int)Math.Round(change.Start.TotalMilliseconds),
                (int)Math.Round(change.Length.TotalMilliseconds)
            )
        );
    }

    /// <inheritdoc />
    public event EventHandler? FrameInvalidated;

    /// <inheritdoc />
    public SkiaMapRenderer Renderer =>
        field ??= new SkiaMapRenderer(new SkiaImageCache(_images, new SkiaImageFactory()), FontAtlasCatalog.Empty);

    /// <summary>Writes a dragged part's new time.</summary>
    public RelayCommand<TimelineChange> ChangeCommand { get; }

    /// <summary>Whether it is playing.</summary>
    public bool IsPlaying
    {
        get => _playing;
        set
        {
            if (value != _playing)
            {
                PlayPause();
            }
        }
    }

    /// <summary>Whether it starts over when it ends.</summary>
    public bool Repeat
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    /// <summary>25, 50 or 100 percent, as a place in the list.</summary>
    public int SpeedIndex
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 0, 2));
    } = 2;

    /// <summary>The <see cref="EffectPlayAs"/>, as a place in the list.</summary>
    public int PlayAsIndex
    {
        get;
        set => Choose(ref field, value, 2);
    }

    /// <summary>Whether it happens to the other character (0) or to the one doing it (1).</summary>
    public int TargetIndex
    {
        get;
        set => Choose(ref field, value, 1);
    }

    /// <summary>Right, down, left or up.</summary>
    public int FacingIndex
    {
        get;
        set => Choose(ref field, value, 3);
    }

    /// <summary>The <see cref="EffectBackground"/>, as a place in the list.</summary>
    public int BackgroundIndex
    {
        get;
        set => Choose(ref field, value, 4);
    }

    /// <summary>Shows it as a player who asked for less flashing sees it.</summary>
    public bool ReduceFlashing
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Restart();
            }
        }
    }

    /// <summary>The moment shown, in milliseconds. Setting it stops there.</summary>
    public double Time
    {
        // Never past the end: a slider cuts that off and writes it back, which would read as a drag.
        get => Math.Min(_time, Length);
        set
        {
            // The slider also writes back what it was just given.
            if (Math.Abs(value - Time) < 1)
            {
                return;
            }

            _time = Math.Clamp(value, 0, Length);
            _scrubbed = true;
            SetPlaying(false);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Position));
            Invalidate();
        }
    }

    /// <summary>How long one play takes, in milliseconds.</summary>
    public int Length { get; private set; } = 500;

    /// <summary>The moment shown, as the time line has it.</summary>
    public TimeSpan Position
    {
        get => TimeSpan.FromMilliseconds(Time);
        set => Time = value.TotalMilliseconds;
    }

    /// <summary>The length of the time line.</summary>
    public TimeSpan Duration => TimeSpan.FromMilliseconds(Length);

    /// <summary>Something that lasts or flies runs on another clock than the parts, so no moment is marked.</summary>
    public bool ShowsPosition => PlayAsIndex == (int)EffectPlayAs.Once;

    /// <summary>Whether there is an effect to show.</summary>
    public bool HasEffect => _effect is not null;

    /// <summary>Light, normal or heavy, with what to lower.</summary>
    public string CostText { get; private set; } = string.Empty;

    /// <summary>What the preview cannot show as things are.</summary>
    public string Notes { get; private set; } = string.Empty;

    /// <summary>The parts of the effect.</summary>
    public IReadOnlyList<TimelineClip> Parts { get; private set; } = [];

    /// <summary>The parts laid out on tracks.</summary>
    public IReadOnlyList<TimelineTrack> Tracks { get; private set; } = [];

    /// <summary>The clip of the part being edited; choosing one goes to its start and picks its part.</summary>
    public TimelineClip? SelectedClip
    {
        get
        {
            // Several clips may stand for one part: the one that was chosen stays marked.
            var mine = Parts.Where(clip => ((EffectClip)clip.Tag!).Part == Selected).ToList();
            return mine.FirstOrDefault(clip => clip.Id == _chosen) ?? mine.FirstOrDefault();
        }
        set
        {
            // No choice is reported while the tracks are rebuilt.
            if (value?.Tag is not EffectClip clip || value.Id == SelectedClip?.Id)
            {
                return;
            }

            _chosen = value.Id;
            Time = clip.Start;
            Pick?.Invoke(clip.Part);
        }
    }

    /// <summary>Who uses the effect.</summary>
    public IReadOnlyList<string> UsedBy { get; private set; } = [];

    /// <summary>The part being edited, marked on the time line.</summary>
    internal EffectPartId? Selected
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Describe();
            }
        }
    }

    /// <summary>Chooses a part, set by the editor that owns the part list.</summary>
    internal Action<EffectPartId>? Pick { get; set; }

    /// <summary>Writes a part's new time, set by the editor that owns the form.</summary>
    internal Action<EffectTiming>? Write { get; set; }

    /// <summary>The options the picture is drawn with.</summary>
    public EffectSceneOptions Options =>
        new(
            (EffectPlayAs)PlayAsIndex,
            TargetIndex == 1,
            FacingIndex switch
            {
                1 => Direction.Down,
                2 => Direction.Left,
                3 => Direction.Up,
                _ => Direction.Right,
            },
            (EffectBackground)BackgroundIndex,
            ReduceFlashing
        );

    /// <summary>Takes up changes to the effect and moves time on.</summary>
    /// <param name="seconds">Time since the last call.</param>
    public void Advance(double seconds)
    {
        _gate.Advance(seconds);
        var (game, effect) = _read();
        if (!ReferenceEquals(effect, _effect) || !ReferenceEquals(game, _game))
        {
            var changed = !Equals(effect, _effect);
            _game = game;
            _effect = effect;
            Describe();
            if (changed)
            {
                Restart();
            }

            return;
        }

        if (_effect is null || !IsPlaying)
        {
            return;
        }

        _time +=
            Math.Max(0, seconds)
            * 1000
            * (
                SpeedIndex switch
                {
                    0 => 0.25,
                    1 => 0.5,
                    _ => 1,
                }
            );
        // Flashes are kept more than a second apart, so a flashing effect does not repeat sooner.
        var period = _effect.FlashOpacity > 0 ? Math.Max(Length + GapMs, 1300) : Length + GapMs;
        if (_time >= period && Repeat)
        {
            Restart();
            return;
        }

        if (!Repeat && _time >= Length)
        {
            _time = Length;
            SetPlaying(false);
        }

        OnPropertyChanged(nameof(Time));
        OnPropertyChanged(nameof(Position));
        Invalidate();
    }

    /// <inheritdoc />
    public MapCanvasFrame? BuildFrame(int width, int height)
    {
        if (_game is null || _effect is null || width <= 0 || height <= 0)
        {
            return null;
        }

        var gate = new FlashGate();
        if (!_mayFlash)
        {
            gate.TryFlash();
        }

        // Dragging the time line back and forth must not flash at will.
        var options = _scrubbed ? Options with { ReduceFlashing = true } : Options;
        var (list, camera) = EffectScene.Build(_game, _effect, options, _time, _zoom, width, height, gate, Maps(_game));
        return new MapCanvasFrame(list, camera, _game.Revision, []);
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY) { }

    /// <inheritdoc />
    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke) => false;

    /// <inheritdoc />
    public void PanByScreen(int deltaX, int deltaY) { }

    /// <inheritdoc />
    public void ZoomAt(int screenX, int screenY, int direction)
    {
        _zoom = Math.Clamp(_zoom + Math.Sign(direction), 1, 6);
        Invalidate();
    }

    private MapSceneBuilder Maps(ContentSnapshot game)
    {
        if (_maps is null || !ReferenceEquals(_mapsOf, game.Assets))
        {
            (_mapsOf, _maps) = (game.Assets, new MapSceneBuilder(game.Assets, game.Rules.TileSize));
        }

        return _maps;
    }

    private void Choose(
        ref int field,
        int value,
        int last,
        [System.Runtime.CompilerServices.CallerMemberName] string? name = null
    )
    {
        // A list being rebuilt reports no choice for a moment.
        if (value >= 0 && SetProperty(ref field, Math.Min(value, last), name))
        {
            Describe();
            Restart();
        }
    }

    private void SetPlaying(bool value) => SetProperty(ref _playing, value, nameof(IsPlaying));

    private void PlayPause()
    {
        if (!_playing && _time >= Length)
        {
            SetPlaying(true);
            Restart();
            return;
        }

        SetPlaying(!_playing);
        if (_playing && _scrubbed)
        {
            // Playing on from where the time line was dragged asks again before it flashes.
            _scrubbed = false;
            _mayFlash =
                _effect is { FlashOpacity: > 0 } effect
                && _time < effect.FlashMs
                && !ReduceFlashing
                && _gate.TryFlash();
        }
    }

    private void Restart()
    {
        _time = 0;
        _scrubbed = false;
        _mayFlash = _effect is { FlashOpacity: > 0 } && !ReduceFlashing && _gate.TryFlash();
        Length = _effect is null ? 500 : EffectScene.LengthMs(_effect, (EffectPlayAs)PlayAsIndex);
        OnPropertyChanged(nameof(Length));
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(ShowsPosition));
        OnPropertyChanged(nameof(Time));
        OnPropertyChanged(nameof(Position));
        Invalidate();
    }

    private void Retime(EffectTiming timing) => Write?.Invoke(timing);

    private void Invalidate() => FrameInvalidated?.Invoke(this, EventArgs.Empty);

    private void Describe()
    {
        CostText = string.Empty;
        Notes = string.Empty;
        Parts = [];
        UsedBy = [];
        if (_game is not null && _effect is { } effect)
        {
            CostText = Cost(effect);
            Notes = string.Join(" ", NotesOf(effect));
            Parts = EffectTimeline.Clips(effect, id => _images.NameOf(id) ?? "Missing file", Retime);
            UsedBy = UsersOf(_game, effect);
        }
        Tracks = EffectTimeline.Tracks(Parts);
        OnPropertyChanged(nameof(HasEffect));
        OnPropertyChanged(nameof(CostText));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(Parts));
        // The choice goes first, so the rebuilt tracks do not bring back the old one.
        OnPropertyChanged(nameof(SelectedClip));
        OnPropertyChanged(nameof(Tracks));
        OnPropertyChanged(nameof(UsedBy));
    }

    private static string Cost(VisualEffectDefinition effect)
    {
        var pieces = effect.Particles.Sum(static group => group.Count);
        return pieces switch
        {
            <= 50 => FormattableString.Invariant($"Cost: light ({pieces} pieces)"),
            <= 200 => FormattableString.Invariant($"Cost: normal ({pieces} pieces)"),
            _ => FormattableString.Invariant(
                $"Cost: heavy ({pieces} pieces). Lower \"How many\" if many play at once."
            ),
        };
    }

    private IEnumerable<string> NotesOf(VisualEffectDefinition effect)
    {
        if (effect.DurationMs == 0)
        {
            yield return "Nothing to see yet: add particles, a picture or a light.";
        }

        if (effect.Sound is not null)
        {
            yield return "The sound plays in the game, not here.";
        }

        if (effect.LightRadius > 0 && BackgroundIndex != (int)EffectBackground.Night)
        {
            yield return "Choose Night to see the light.";
        }

        if (PlayAsIndex != (int)EffectPlayAs.Once && (effect.ShakePixels > 0 || effect.FlashOpacity > 0))
        {
            yield return "Something that lasts never shakes or flashes the screen.";
        }
    }

    private static List<string> UsersOf(ContentSnapshot game, VisualEffectDefinition effect)
    {
        var names = ContentProject
            .UsesOfDefinition(game, effect.Id)
            .Select(use =>
                FormattableString.Invariant($"{char.ToUpperInvariant(use.Kind[0])}{use.Kind[1..]}: {NameOf(game, use)}")
            )
            .ToList();
        if (effect.Moment != VisualEffectMoment.None)
        {
            names.Insert(0, "The game, by itself (\"Also plays on\")");
        }

        if (names.Count == 0)
        {
            names.Add("Nothing uses it yet.");
        }

        return names;
    }

    private static string NameOf(ContentSnapshot game, ReferenceUsage use)
    {
        var id = Guid.Parse(use.Id);
        var definitions = game.Definitions;
        var name = use.Kind switch
        {
            "spell" => definitions.Get<SpellDefinition>().Items.FirstOrDefault(x => x.Id.Value == id)?.Name,
            "status" => definitions.Get<StatusDefinition>().Items.FirstOrDefault(x => x.Id.Value == id)?.Name,
            "item" => definitions.Items.Items.FirstOrDefault(x => x.Id.Value == id)?.Name,
            "npc" => definitions.Npcs.Items.FirstOrDefault(x => x.Id.Value == id)?.Name,
            "event" => definitions.Events.Items.FirstOrDefault(x => x.Id.Value == id)?.Name,
            _ => null,
        };
        return DefinitionLabel.For(id, name ?? default, game.Localization);
    }
}
