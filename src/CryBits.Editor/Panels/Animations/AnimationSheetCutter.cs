using System.Collections.ObjectModel;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;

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

/// <summary>Choosing a sheet and the pattern that cuts it.</summary>
public sealed class AnimationSheetCutter : ViewModelBase
{
    private readonly AnimationsViewModel _owner;
    private readonly EditorAssetImageSource _images;
    private readonly ObservableCollection<SheetEntry> _sheets = [];
    private SheetEntry? _selected;
    private PatternChoice _pattern;
    private OrderChoice _order;

    internal AnimationSheetCutter(AnimationsViewModel owner, EditorAssetImageSource images)
    {
        _owner = owner;
        _images = images;
        _pattern = Patterns[0];
        _order = Orders[0];
        CutCommand = new RelayCommand(Cut, () => _owner.Session is not null && SelectedSheet is not null);
    }

    /// <summary>The character sheets of the game.</summary>
    public IReadOnlyList<SheetEntry> Sheets => _sheets;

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

    /// <summary>The chosen sheet.</summary>
    public SheetEntry? SelectedSheet
    {
        get => _selected;
        set
        {
            // A list being refilled reports no selection for a moment.
            if (!_owner.Reloading && SetProperty(ref _selected, value))
            {
                GuessPattern();
                _owner.Preview.Show();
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
        get;
        set => SetProperty(ref field, value);
    } = 1;

    /// <summary>How many pictures each direction has, for the patterns that do not fix it.</summary>
    public int Pictures
    {
        get;
        set => SetProperty(ref field, value);
    } = 4;

    /// <summary>Empty pixels around the sheet the next cut leaves out.</summary>
    public int Edge
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Empty pixels between pictures the next cut leaves out.</summary>
    public int Gap
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Whether <see cref="Character"/> matters.</summary>
    public bool NeedsCharacter => Pattern.Kind == SheetPatternKind.RpgMakerEight;

    /// <summary>Whether <see cref="Pictures"/> matters.</summary>
    public bool NeedsPictures =>
        Pattern.Kind is SheetPatternKind.DirectionRows or SheetPatternKind.DirectionColumns or SheetPatternKind.Strip;

    /// <summary>Whether <see cref="Order"/> matters.</summary>
    public bool NeedsOrder => Pattern.Kind is SheetPatternKind.DirectionRows or SheetPatternKind.DirectionColumns;

    internal void Reload(IEnumerable<AssetDescriptor> assets, AssetId? previous)
    {
        SheetEntry[] sheets =
        [
            .. assets
                .Where(static asset => asset.Kind == AssetKind.SpriteSheet)
                .Select(asset => new SheetEntry(
                    asset.Id,
                    Path.GetFileName(_images.FileOf(asset.Id)) ?? asset.Id.Value.ToString("D")
                ))
                .OrderBy(static entry => entry.Name, StringComparer.OrdinalIgnoreCase),
        ];
        if (!sheets.SequenceEqual(_sheets))
        {
            _owner.Reloading = true;
            _sheets.Clear();
            foreach (var sheet in sheets)
            {
                _sheets.Add(sheet);
            }

            _owner.Reloading = false;
        }

        _selected = null;
        OnPropertyChanged(nameof(SelectedSheet));
        _selected = sheets.FirstOrDefault(entry => entry.Id == previous) ?? sheets.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedSheet));
        if (_selected?.Id != previous)
        {
            GuessPattern();
        }
    }

    internal void Clear()
    {
        _selected = null;
        _sheets.Clear();
        OnPropertyChanged(nameof(SelectedSheet));
        CutCommand.RaiseCanExecuteChanged();
    }

    internal void RefreshCanCut() => CutCommand.RaiseCanExecuteChanged();

    private void GuessPattern()
    {
        if (
            SelectedSheet is not { } entry
            || !_owner.Assets.TryGet(entry.Id, out var asset)
            || asset.Width <= 0
            || asset.Height <= 0
        )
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

    private void Cut()
    {
        if (
            _owner.Session is not { } session
            || SelectedSheet is not { } entry
            || !_owner.Assets.TryGet(entry.Id, out var asset)
        )
        {
            return;
        }

        IReadOnlyList<SheetClip> clips;
        try
        {
            clips = SheetPatterns.Cut(
                asset.Width,
                asset.Height,
                new SheetCutOptions(Pattern.Kind, Character, Pictures, Order.Code, Edge, Gap)
            );
        }
        catch (ArgumentException exception)
        {
            _owner.SetStatus(exception.Message.Split(" (Parameter", StringSplitOptions.None)[0]);
            return;
        }

        var first = clips[0].Directions[0][0];
        var (kept, dropped) = OtherClips(asset, clips[0].Directions.Count, first);
        // A pivot, and the hands and heads, the maker already has for pictures of this size stay.
        var sameSize = asset.Frames is [var old, ..] && old.Width == first.Width && old.Height == first.Height;
        var cut = SheetPatterns.Build([.. clips, .. kept], sameSize ? asset.SpriteSheet?.Anchors ?? default : default);
        var (x, y) =
            sameSize && (asset.PivotX, asset.PivotY) != (0, 0)
                ? (asset.PivotX, asset.PivotY)
                : SheetPatterns.Pivot(first.Width, first.Height, _owner.TileSize);
        session.Apply(new SetSheetAnimationsEdit(asset.Id, cut.Frames, cut.Sheet, x, y));
        _owner.SetStatus(
            dropped.Count == 0
                ? $"Cut {entry.Name}. Save to use it in the game."
                : $"Cut {entry.Name}. Removed {string.Join(", ", dropped)}: the pictures no longer fit. Undo brings them back."
        );
        _owner.RaiseEditStaged();
    }

    // A new cut replaces idle and walk. Other animations stay while their pictures still fit.
    private static (List<SheetClip> Kept, List<string> Dropped) OtherClips(
        AssetDescriptor asset,
        int directions,
        AnimationFrame cell
    )
    {
        var kept = new List<SheetClip>();
        var dropped = new List<string>();
        foreach (var clip in asset.SpriteSheet is null ? [] : SheetPatterns.Read(asset))
        {
            if (clip.Name is "idle" or "walk")
            {
                continue;
            }

            if (
                clip.Directions.Count != directions
                || clip.Directions.SelectMany(static pictures => pictures)
                    .Any(frame => frame.Width != cell.Width || frame.Height != cell.Height)
            )
            {
                dropped.Add(clip.Name);
                continue;
            }

            kept.Add(clip);
        }

        return (kept, dropped);
    }

    internal static bool TryCut(AssetDescriptor asset, SheetCutOptions options, out SheetCut? cut)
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

    internal static AssetDescriptor With(AssetDescriptor asset, SheetCut cut, int pivotX, int pivotY) =>
        new(
            asset.Id,
            asset.Kind,
            asset.ContentHash,
            asset.Width,
            asset.Height,
            pivotX,
            pivotY,
            asset.AtlasPage,
            cut.Frames,
            cut.Sheet
        );
}
