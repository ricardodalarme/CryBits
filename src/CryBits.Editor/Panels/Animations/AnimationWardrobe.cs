using System.Collections.ObjectModel;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Animations;

/// <summary>A class look to preview with.</summary>
/// <param name="Look">The look, or <see langword="null"/> for the sheet alone.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record LookChoice(LookDefinition? Look, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>An item the preview can wear.</summary>
public sealed class WearChoice : ViewModelBase
{
    private readonly Action _changed;
    private bool _isWorn;

    internal WearChoice(Guid id, string name, ItemAppearance appearance, bool isWorn, Action changed)
    {
        Id = id;
        Name = name;
        Appearance = appearance;
        _isWorn = isWorn;
        _changed = changed;
    }

    /// <summary>The item.</summary>
    public Guid Id { get; }

    /// <summary>The item name.</summary>
    public string Name { get; }

    /// <summary>What wearing it shows and hides.</summary>
    public ItemAppearance Appearance { get; }

    /// <summary>Whether the preview wears it.</summary>
    public bool IsWorn
    {
        get => _isWorn;
        set
        {
            if (SetProperty(ref _isWorn, value))
            {
                _changed();
            }
        }
    }
}

/// <summary>The preview with body, clothes, hair and weapons on top of each other.</summary>
public sealed class AnimationWardrobe : ViewModelBase
{
    private readonly AnimationsViewModel _owner;
    private readonly ObservableCollection<LookChoice> _looks = [];
    private readonly ObservableCollection<WearChoice> _wearables = [];
    private DefinitionSet? _definitions;
    private LookChoice? _look;

    internal AnimationWardrobe(AnimationsViewModel owner)
    {
        _owner = owner;
    }

    /// <summary>The class looks of the game, after no look at all.</summary>
    public IReadOnlyList<LookChoice> Looks => _looks;

    /// <summary>The items that show on a character.</summary>
    public IReadOnlyList<WearChoice> Wearables => _wearables;

    /// <summary>The look the preview starts from.</summary>
    public LookChoice? SelectedLook
    {
        get => _look;
        set
        {
            if (!_owner.Reloading && value is not null && SetProperty(ref _look, value))
            {
                Dress();
            }
        }
    }

    /// <summary>What the preview draws.</summary>
    public IReadOnlyList<PreviewLayer> Layers
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>What does not fit, one sentence each.</summary>
    public IReadOnlyList<string> Report
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    internal void ShowWearables(DefinitionSet definitions, Content.Localization.LocalizationSet text)
    {
        _definitions = definitions;
        var worn = _wearables.Where(static choice => choice.IsWorn).Select(static choice => choice.Id).ToHashSet();
        var chosen = _look?.Look?.Id;

        _owner.Reloading = true;
        _looks.Clear();
        _looks.Add(new LookChoice(null, "No class look"));
        foreach (var characterClass in definitions.Classes.Items)
        {
            var name = DefinitionLabel.For(characterClass.Id.Value, characterClass.Name, text);
            for (var index = 0; index < characterClass.Looks.Length; index++)
            {
                _looks.Add(
                    new LookChoice(
                        characterClass.Looks[index],
                        FormattableString.Invariant($"{name}, look {index + 1}")
                    )
                );
            }
        }

        _look = null;
        OnPropertyChanged(nameof(SelectedLook));
        _look = _looks.FirstOrDefault(choice => choice.Look?.Id == chosen) ?? _looks[0];
        _wearables.Clear();
        foreach (var item in definitions.Items.Items)
        {
            if (item.Appearance is { } appearance && !appearance.AddLayers.IsEmpty)
            {
                _wearables.Add(
                    new WearChoice(
                        item.Id.Value,
                        DefinitionLabel.For(item.Id.Value, item.Name, text),
                        appearance,
                        worn.Contains(item.Id.Value),
                        Dress
                    )
                );
            }
        }

        _owner.Reloading = false;
        OnPropertyChanged(nameof(SelectedLook));
    }

    internal void Dress()
    {
        if (_owner.Cutter.SelectedSheet is not { } entry || _owner.Preview.Shown is not { } body)
        {
            Layers = [];
            Report = [];
            return;
        }

        var layers = LayerPreview.Dress(
            entry.Id,
            _look?.Look,
            _wearables.Where(static choice => choice.IsWorn).Select(static choice => choice.Appearance)
        );
        Layers =
        [
            .. layers
                .Select(layer =>
                    layer.Sheet == entry.Id ? new PreviewLayer(_owner.Preview.ImagePath, body, layer)
                    : AsPlayed(layer.Sheet) is { } asset
                        ? new PreviewLayer(_owner.Images.FileOf(layer.Sheet), asset, layer)
                    : null
                )
                .OfType<PreviewLayer>(),
        ];
        Report = BuildReport(entry, body, layers);
    }

    internal void Clear()
    {
        _definitions = null;
        _looks.Clear();
        _wearables.Clear();
        _look = null;
        Layers = [];
        Report = [];
        OnPropertyChanged(nameof(SelectedLook));
    }

    // An uncut 3 by 4 sheet is played as the game plays it.
    internal AssetDescriptor? AsPlayed(AssetId id)
    {
        if (!_owner.Assets.TryGet(id, out var asset))
        {
            return null;
        }

        // A plain image is one held picture, never a sheet to cut.
        if (asset.SpriteSheet is not null || asset.Kind == AssetKind.Texture)
        {
            return asset;
        }

        return AnimationSheetCutter.TryCut(asset, new SheetCutOptions(SheetPatternKind.Walk3x4), out var cut)
            ? AnimationSheetCutter.With(asset, cut!, asset.PivotX, asset.PivotY)
            : null;
    }

    // Everything that can be worn with this sheet, whether the preview wears it now or not.
    private List<string> BuildReport(SheetEntry entry, AssetDescriptor body, IReadOnlyList<LookLayer> shown)
    {
        if (_definitions is null)
        {
            return [];
        }

        var worn = new List<WornSheet>();
        var isPlayer = _definitions.Classes.Items.Any(characterClass => characterClass.Sprite == entry.Id);
        foreach (var choice in _looks)
        {
            if (choice.Look is { } look && look.Layers.Any(layer => layer.Sheet == entry.Id))
            {
                isPlayer = true;
                worn.AddRange(look.Layers.Select(layer => new WornSheet(choice.Name, layer.Sheet)));
            }
        }

        foreach (var item in _wearables)
        {
            if (isPlayer || item.IsWorn)
            {
                worn.AddRange(item.Appearance.AddLayers.Select(layer => new WornSheet(item.Name, layer.Sheet)));
            }
        }

        worn.AddRange(shown.Select(layer => new WornSheet("Preview", layer.Sheet)));

        var lines = new List<string>();
        // A held picture follows the hand or head, so it need not match this sheet.
        var held = _looks
            .SelectMany(static choice => choice.Look?.Layers ?? [])
            .Concat(_wearables.SelectMany(static item => item.Appearance.AddLayers))
            .Where(static layer => layer.HeldAt != AnchorPoint.None)
            .Select(static layer => layer.Sheet)
            .ToHashSet();
        var others = worn.Where(sheet => sheet.Sheet != entry.Id && !held.Contains(sheet.Sheet))
            .DistinctBy(static sheet => sheet.Sheet)
            .ToArray();
        foreach (var other in others)
        {
            var file = Path.GetFileName(_owner.Images.FileOf(other.Sheet)) ?? "a missing file";
            var problems = AsPlayed(other.Sheet) is { } asset
                ? LayerPreview.Mismatches(body, asset)
                : ["it is not cut yet, so it does not show."];
            lines.AddRange(problems.Select(problem => $"{other.Name} ({file}): {problem}"));
        }

        if (lines.Count > 0)
        {
            lines.Insert(
                0,
                "Each sheet worn with this one plays its own animations. Make the same change on the sheets below."
            );
        }
        else if (others.Length > 0)
        {
            lines.Add("Everything worn with this sheet matches it.");
        }

        return lines;
    }
}
