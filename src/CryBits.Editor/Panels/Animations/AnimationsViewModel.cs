using CryBits.Content.Pipeline.Session;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using System.Collections.ObjectModel;

namespace CryBits.Editor.Panels.Animations;

/// <summary>One character sheet.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Name">The file name.</param>
public sealed record SheetEntry(AssetId Id, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>A layout a sheet can be cut with.</summary>
/// <param name="Kind">The pattern.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record PatternChoice(SheetPatternKind Kind, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>The order a sheet lists its directions in.</summary>
/// <param name="Code">The letters U, R, D and L.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record OrderChoice(string Code, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>Cuts character sheets into animations and plays them.</summary>
/// <remarks>Choosing a sheet or a pattern changes nothing: only <see cref="CutCommand"/> edits the game.</remarks>
public sealed partial class AnimationsViewModel : EditorModuleViewModel
{
    private readonly EditorAssetImageSource _images;
    private readonly ObservableCollection<SheetEntry> _sheets = [];
    private readonly ObservableCollection<string> _clips = [];
    private IProjectSession? _session;
    private AssetCatalog _assets = AssetCatalog.Empty;
    private int _tileSize = 32;
    private SheetEntry? _selected;
    private PatternChoice _pattern;
    private OrderChoice _order;
    private int _character = 1;
    private int _pictures = 4;
    private int _edge;
    private int _gap;
    private string? _clip;
    private AssetDescriptor? _shown;
    private string _summary = string.Empty;
    private bool _isPlaying = true;
    private bool _isSlow;
    private bool _showPrevious;
    private long _tick;
    private int _beat;
    private bool _reloading;

    /// <summary>Creates the module.</summary>
    public AnimationsViewModel(EditorAssetImageSource images)
        : base("animations", "Animations", "Cut character sheets into animations and watch them.")
    {
        ArgumentNullException.ThrowIfNull(images);
        _images = images;
        _pattern = Patterns[0];
        _order = Orders[0];
        CutCommand = new RelayCommand(Cut, () => _session is not null && SelectedSheet is not null);
        PlayPauseCommand = new RelayCommand(() => IsPlaying = !IsPlaying);
        StepCommand = new RelayCommand(Step);
        InitializeEditing();
        InitializeAnchors();
        InitializeMap();
    }

    /// <summary>Raised after an edit, so the shell validates.</summary>
    public event EventHandler? EditStaged;

    /// <summary>The character sheets of the game.</summary>
    public IReadOnlyList<SheetEntry> Sheets => _sheets;

    /// <summary>The animations of the chosen sheet.</summary>
    public IReadOnlyList<string> Clips => _clips;

    /// <summary>The ready cutting patterns.</summary>
    public IReadOnlyList<PatternChoice> Patterns { get; } =
    [
        new(SheetPatternKind.Walk3x4, "3 × 4 walking sheet (up, right, down, left)"),
        new(SheetPatternKind.RpgMakerSingle, "RPG Maker VX / Ace / MV / MZ, one character"),
        new(SheetPatternKind.RpgMakerEight, "RPG Maker VX / Ace / MV / MZ, eight characters"),
        new(SheetPatternKind.RpgMakerXp, "RPG Maker XP (4 × 4)"),
        new(SheetPatternKind.DirectionRows, "Each row is a direction"),
        new(SheetPatternKind.DirectionColumns, "Each column is a direction"),
        new(SheetPatternKind.Strip, "One row, same in every direction"),
    ];

    /// <summary>The direction orders of the patterns that do not fix one.</summary>
    public IReadOnlyList<OrderChoice> Orders { get; } =
    [
        new("DLRU", "Down, left, right, up"),
        new("URDL", "Up, right, down, left"),
        new("DULR", "Down, up, left, right"),
        new("DURL", "Down, up, right, left"),
        new("DRUL", "Down, right, up, left"),
        new("DLUR", "Down, left, up, right"),
        new("DUR", "Down, up, right (left is mirrored)"),
        new("DRU", "Down, right, up (left is mirrored)"),
        new("DUL", "Down, up, left (right is mirrored)"),
    ];

    /// <summary>The characters of an eight character sheet.</summary>
    public IReadOnlyList<int> Characters { get; } = [1, 2, 3, 4, 5, 6, 7, 8];

    /// <summary>Cuts the chosen sheet into idle and walk animations.</summary>
    public RelayCommand CutCommand { get; }

    /// <summary>Starts or stops the preview.</summary>
    public RelayCommand PlayPauseCommand { get; }

    /// <summary>Shows the next picture while paused.</summary>
    public RelayCommand StepCommand { get; }

    /// <summary>The chosen sheet.</summary>
    public SheetEntry? SelectedSheet
    {
        get => _selected;
        set
        {
            // A list being refilled reports no selection for a moment.
            if (!_reloading && SetProperty(ref _selected, value))
            {
                GuessPattern();
                Show();
                CutCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>The pattern the next cut uses.</summary>
    public PatternChoice Pattern
    {
        get => _pattern;
        set
        {
            if (value is not null && SetProperty(ref _pattern, value))
            {
                OnPropertyChanged(nameof(NeedsCharacter));
                OnPropertyChanged(nameof(NeedsPictures));
                OnPropertyChanged(nameof(NeedsOrder));
            }
        }
    }

    /// <summary>The direction order the next cut uses.</summary>
    public OrderChoice Order
    {
        get => _order;
        set
        {
            if (value is not null)
            {
                SetProperty(ref _order, value);
            }
        }
    }

    /// <summary>Which character of an eight character sheet the next cut takes.</summary>
    public int Character
    {
        get => _character;
        set => SetProperty(ref _character, value);
    }

    /// <summary>How many pictures each direction has, for the patterns that do not fix it.</summary>
    public int Pictures
    {
        get => _pictures;
        set => SetProperty(ref _pictures, value);
    }

    /// <summary>Empty pixels around the sheet the next cut leaves out.</summary>
    public int Edge
    {
        get => _edge;
        set => SetProperty(ref _edge, value);
    }

    /// <summary>Empty pixels between pictures the next cut leaves out.</summary>
    public int Gap
    {
        get => _gap;
        set => SetProperty(ref _gap, value);
    }

    /// <summary>Whether <see cref="Character"/> matters.</summary>
    public bool NeedsCharacter => Pattern.Kind == SheetPatternKind.RpgMakerEight;

    /// <summary>Whether <see cref="Pictures"/> matters.</summary>
    public bool NeedsPictures =>
        Pattern.Kind is SheetPatternKind.DirectionRows or SheetPatternKind.DirectionColumns or SheetPatternKind.Strip;

    /// <summary>Whether <see cref="Order"/> matters.</summary>
    public bool NeedsOrder => Pattern.Kind is SheetPatternKind.DirectionRows or SheetPatternKind.DirectionColumns;

    /// <summary>The animation being watched.</summary>
    public string? SelectedClip
    {
        get => _clip;
        set
        {
            if (!_reloading && SetProperty(ref _clip, value))
            {
                Tick = 0;
                ShowSteps();
            }
        }
    }

    /// <summary>The sheet as the game plays it, or <see langword="null"/> when it is not cut.</summary>
    public AssetDescriptor? Shown
    {
        get => _shown;
        private set => SetProperty(ref _shown, value);
    }

    /// <summary>The image file of the chosen sheet.</summary>
    public string? ImagePath => SelectedSheet is { } sheet ? _images.FileOf(sheet.Id) : null;

    /// <summary>What the chosen sheet holds, in words.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Whether the preview runs.</summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (SetProperty(ref _isPlaying, value))
            {
                OnPropertyChanged(nameof(PlayText));
            }
        }
    }

    /// <summary>The label of the play button.</summary>
    public string PlayText => IsPlaying ? "Pause" : "Play";

    /// <summary>Whether the preview runs at a quarter of the speed.</summary>
    public bool IsSlow
    {
        get => _isSlow;
        set => SetProperty(ref _isSlow, value);
    }

    /// <summary>Whether the preview also shows the step before, lightly.</summary>
    public bool ShowPrevious
    {
        get => _showPrevious;
        set => SetProperty(ref _showPrevious, value);
    }

    /// <summary>The preview clock, in game ticks.</summary>
    public long Tick
    {
        get => _tick;
        private set => SetProperty(ref _tick, value);
    }

    /// <summary>Moves the preview by one beat of the game clock, if it is playing.</summary>
    public void Advance()
    {
        if (IsPlaying && (!IsSlow || ++_beat % 4 == 0))
        {
            Tick++;
        }
    }

    /// <summary>Follows a newly opened game.</summary>
    public void AttachSession(IProjectSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        DetachSession();
        _session = session;
        _session.StateChanged += OnSessionStateChanged;
        Reload();
    }

    /// <summary>Forgets the game.</summary>
    public void DetachSession()
    {
        if (_session is not null)
        {
            _session.StateChanged -= OnSessionStateChanged;
            _session = null;
        }

        _assets = AssetCatalog.Empty;
        _definitions = null;
        ShowMaps(null);
        _looks.Clear();
        _wearables.Clear();
        _look = null;
        _selected = null;
        _sheets.Clear();
        OnPropertyChanged(nameof(SelectedSheet));
        Show();
        CutCommand.RaiseCanExecuteChanged();
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        if (_session is null || !_session.TryGetDraftSnapshot(out var draft))
        {
            return;
        }

        _assets = draft.Assets;
        _tileSize = draft.Rules.TileSize;
        ShowWearables(draft.Definitions, draft.Localization);
        ShowMarkChoices(draft);
        ShowMaps(draft);
        var previous = _selected?.Id;
        SheetEntry[] sheets =
        [
            .. _assets.Items
                .Where(static asset => asset.Kind == AssetKind.SpriteSheet)
                .Select(asset => new SheetEntry(asset.Id, Path.GetFileName(_images.FileOf(asset.Id)) ?? asset.Id.Value.ToString("D")))
                .OrderBy(static entry => entry.Name, StringComparer.OrdinalIgnoreCase),
        ];
        if (!sheets.SequenceEqual(_sheets))
        {
            _reloading = true;
            _sheets.Clear();
            foreach (var sheet in sheets)
            {
                _sheets.Add(sheet);
            }

            _reloading = false;
        }

        _selected = null;
        OnPropertyChanged(nameof(SelectedSheet));
        _selected = sheets.FirstOrDefault(entry => entry.Id == previous) ?? sheets.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedSheet));
        if (_selected?.Id != previous)
        {
            GuessPattern();
        }

        Show();
        CutCommand.RaiseCanExecuteChanged();
    }

    private void GuessPattern()
    {
        if (SelectedSheet is not { } entry || !_assets.TryGet(entry.Id, out var asset) || asset.Width <= 0 || asset.Height <= 0)
        {
            return;
        }

        var guess = SheetPatterns.Guess(asset.Width, asset.Height);
        Pattern = Patterns.First(choice => choice.Kind == guess.Pattern);
        Pictures = guess.Pictures;
        Character = 1;
        Edge = 0;
        Gap = 0;
    }

    private void Show()
    {
        var asset = SelectedSheet is { } entry ? AsPlayed(entry.Id) : null;
        var note = string.Empty;
        if (SelectedSheet is { } chosen && _assets.TryGet(chosen.Id, out var raw) && raw.SpriteSheet is null)
        {
            note = asset is null
                ? "Not cut yet. Pick a pattern and press Cut."
                : "Not cut yet: the game reads it as a 3 × 4 walking sheet.";
        }

        var previous = _clip;
        var names = asset?.SpriteSheet?.Animations.Select(static clip => clip.Name).ToArray() ?? [];
        if (!names.SequenceEqual(_clips))
        {
            _reloading = true;
            _clips.Clear();
            foreach (var name in names)
            {
                _clips.Add(name);
            }

            _reloading = false;
        }

        // A refilled box has dropped its choice. Saying "none" first makes it take the same name again.
        _clip = null;
        OnPropertyChanged(nameof(SelectedClip));
        _clip = previous is not null && names.Contains(previous) ? previous
            : names.Contains("walk") ? "walk"
            : names.FirstOrDefault();
        Shown = asset;
        OnPropertyChanged(nameof(SelectedClip));
        OnPropertyChanged(nameof(ImagePath));
        Summary = asset?.SpriteSheet is { } sheet ? Describe(asset, sheet, note) : note;
        ShowDirections();
        ShowSteps();
        Dress();
    }

    private static string Describe(AssetDescriptor asset, SpriteSheetDefinition sheet, string note)
    {
        var frame = asset.Frames[0];
        var clips = string.Join(", ", sheet.Animations.Select(clip =>
            FormattableString.Invariant($"{clip.Name} ({clip.FramesPerDirection(sheet.Directions)})")));
        var facing = sheet.Directions == SpriteSheetDirections.One ? "1 direction" : $"{(int)sheet.Directions} directions";
        var text = FormattableString.Invariant($"{frame.Width}×{frame.Height} pixels · {facing} · {clips}");
        return note.Length == 0 ? text : $"{note} {text}";
    }

    private void Cut()
    {
        if (_session is null || SelectedSheet is not { } entry || !_assets.TryGet(entry.Id, out var asset))
        {
            return;
        }

        IReadOnlyList<SheetClip> clips;
        try
        {
            clips = SheetPatterns.Cut(
                asset.Width,
                asset.Height,
                new SheetCutOptions(Pattern.Kind, Character, Pictures, Order.Code, Edge, Gap));
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message.Split(" (Parameter", StringSplitOptions.None)[0];
            return;
        }

        var first = clips[0].Directions[0][0];
        var (kept, dropped) = OtherClips(asset, clips[0].Directions.Count, first);
        // A pivot, and the hands and heads, the maker already has for pictures of this size stay.
        var sameSize = asset.Frames is [var old, ..] && old.Width == first.Width && old.Height == first.Height;
        var cut = SheetPatterns.Build([.. clips, .. kept], sameSize ? asset.SpriteSheet?.Anchors ?? default : default);
        var (x, y) = sameSize && (asset.PivotX, asset.PivotY) != (0, 0)
            ? (asset.PivotX, asset.PivotY)
            : SheetPatterns.Pivot(first.Width, first.Height, _tileSize);
        _session.Apply(new SetSheetAnimationsEdit(asset.Id, cut.Frames, cut.Sheet, x, y));
        Status = dropped.Count == 0
            ? $"Cut {entry.Name}. Save to use it in the game."
            : $"Cut {entry.Name}. Removed {string.Join(", ", dropped)}: the pictures no longer fit. Undo brings them back.";
        EditStaged?.Invoke(this, EventArgs.Empty);
    }

    // A new cut replaces idle and walk. Other animations stay while their pictures still fit.
    private static (List<SheetClip> Kept, List<string> Dropped) OtherClips(
        AssetDescriptor asset,
        int directions,
        AnimationFrame cell)
    {
        var kept = new List<SheetClip>();
        var dropped = new List<string>();
        foreach (var clip in asset.SpriteSheet is null ? [] : SheetPatterns.Read(asset))
        {
            if (clip.Name is "idle" or "walk")
            {
                continue;
            }

            if (clip.Directions.Count != directions
                || clip.Directions.SelectMany(static pictures => pictures)
                    .Any(frame => frame.Width != cell.Width || frame.Height != cell.Height))
            {
                dropped.Add(clip.Name);
                continue;
            }

            kept.Add(clip);
        }

        return (kept, dropped);
    }

    private static bool TryCut(AssetDescriptor asset, SheetCutOptions options, out SheetCut? cut)
    {
        try
        {
            cut = SheetPatterns.Build(SheetPatterns.Cut(asset.Width, asset.Height, options));
            return true;
        }
        catch (ArgumentException)
        {
            cut = null;
            return false;
        }
    }

    private static AssetDescriptor With(AssetDescriptor asset, SheetCut cut, int pivotX, int pivotY) =>
        new(asset.Id, asset.Kind, asset.ContentHash, asset.Width, asset.Height, pivotX, pivotY, asset.AtlasPage, cut.Frames, cut.Sheet);

    private void Step()
    {
        IsPlaying = false;
        if (Shown is not { SpriteSheet: { } sheet } asset
            || SelectedClip is null
            || !sheet.TryGetAnimation(SelectedClip, out var clip))
        {
            return;
        }

        // Jump to the start of the next picture of the first direction.
        var elapsed = 0L;
        var count = clip!.FramesPerDirection(sheet.Directions);
        var lengths = Enumerable.Range(0, count)
            .Select(picture => (long)(clip.FrameTicks ?? asset.Frames[clip.FrameIndices[picture]].DurationTicks))
            .ToArray();
        var position = Rendering.SheetPreviewControl.Elapsed(asset, clip, Tick);
        if (position >= lengths.Sum())
        {
            Tick += 1;
            return;
        }

        foreach (var length in lengths)
        {
            elapsed += length;
            if (elapsed > position)
            {
                break;
            }
        }

        Tick += elapsed - position;
    }
}
