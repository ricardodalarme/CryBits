using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Editors.ViewModels;
using System.Collections.ObjectModel;

namespace CryBits.Editors.Modules.Definitions;

/// <summary>One selectable definition in a typed reference picker.</summary>
/// <typeparam name="T">The definition type the option references.</typeparam>
/// <param name="Id">The definition identity.</param>
/// <param name="Label">The display label, derived from the definition's name key.</param>
public sealed record DefinitionReferenceOption<T>(ContentId<T> Id, string Label)
    where T : Definition<T>
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>
/// A typed picker over the definitions of one catalog.
/// </summary>
/// <remarks>
/// The picker never stores a string key: it holds the phantom-typed identity, and the display label is
/// derived from the definition's localization key. A picker that allows no selection models an optional
/// reference; a required picker leaves the selection <see langword="null"/> until the author chooses
/// one, and form validation reports the missing choice.
/// </remarks>
/// <typeparam name="T">The definition type the picker references.</typeparam>
public sealed class DefinitionReferencePicker<T> : ViewModelBase
    where T : Definition<T>
{
    private readonly ObservableCollection<DefinitionReferenceOption<T>> _options = [];
    private DefinitionReferenceOption<T>? _selected;

    /// <summary>Creates a picker.</summary>
    /// <param name="label">The field label.</param>
    /// <param name="allowsNone">Whether the reference may be absent.</param>
    public DefinitionReferencePicker(string label, bool allowsNone = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Label = label;
        AllowsNone = allowsNone;
    }

    /// <summary>The field label.</summary>
    public string Label { get; }

    /// <summary>Whether the reference may be absent.</summary>
    public bool AllowsNone { get; }

    /// <summary>The selectable definitions, in catalog order.</summary>
    public IReadOnlyList<DefinitionReferenceOption<T>> Options => _options;

    /// <summary>The selected definition, or <see langword="null"/> when none is selected.</summary>
    public DefinitionReferenceOption<T>? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>The selected identity, or <see langword="null"/> when none is selected.</summary>
    public ContentId<T>? SelectedId => _selected?.Id;

    /// <summary>Reloads the options from a catalog and keeps a still-valid selection.</summary>
    /// <param name="catalog">The catalog to list.</param>
    /// <exception cref="ArgumentNullException"><paramref name="catalog"/> is <see langword="null"/>.</exception>
    /// <param name="text">The game text, to label options by name.</param>
    public void Load(DefinitionCatalog<T> catalog, LocalizationSet? text = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var previous = SelectedId;
        _options.Clear();
        foreach (var definition in catalog.Items)
        {
            _options.Add(new DefinitionReferenceOption<T>(definition.Id, LabelFor(definition, text)));
        }

        Selected = previous is { } id
            ? _options.FirstOrDefault(option => option.Id == id)
            : null;
    }

    /// <summary>Selects an identity when the picker offers it.</summary>
    /// <param name="id">The identity to select, or <see langword="null"/> to clear the selection.</param>
    public void Select(ContentId<T>? id) =>
        Selected = id is { } value
            ? _options.FirstOrDefault(option => option.Id == value)
            : null;

    private static string LabelFor(T definition, LocalizationSet? text) =>
        DefinitionLabel.For(definition.Id.Value, definition.Name, text);
}

/// <summary>One selectable asset in a typed asset picker.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Kind">The asset kind.</param>
/// <param name="Label">The display label.</param>
public sealed record AssetReferenceOption(AssetId Id, AssetKind Kind, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>
/// A typed picker over the asset catalog.
/// </summary>
/// <remarks>
/// The picker holds an <see cref="AssetId"/>, never a path or a name. An empty identity is never an
/// option: <see cref="AssetId.Empty"/> is not a selectable asset, and "no selection" is represented by
/// a <see langword="null"/> <see cref="Selected"/>.
/// </remarks>
public sealed class AssetReferencePicker : ViewModelBase
{
    private readonly ObservableCollection<AssetReferenceOption> _options = [];
    private AssetReferenceOption? _selected;

    /// <summary>Creates a picker.</summary>
    /// <param name="label">The field label.</param>
    /// <param name="allowsNone">Whether the reference may be absent.</param>
    public AssetReferencePicker(string label, bool allowsNone = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Label = label;
        AllowsNone = allowsNone;
    }

    /// <summary>The field label.</summary>
    public string Label { get; }

    /// <summary>Whether the reference may be absent.</summary>
    public bool AllowsNone { get; }

    /// <summary>The selectable assets, in catalog order.</summary>
    public IReadOnlyList<AssetReferenceOption> Options => _options;

    /// <summary>The file name of an asset, when the open game knows it.</summary>
    public Func<AssetId, string?>? NameOf { get; set; }

    /// <summary>The selected asset, or <see langword="null"/> when none is selected.</summary>
    public AssetReferenceOption? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>The selected identity, or <see langword="null"/> when none is selected.</summary>
    public AssetId? SelectedId => _selected?.Id;

    /// <summary>Reloads the options from a catalog and keeps a still-valid selection.</summary>
    /// <param name="catalog">The asset catalog to list.</param>
    /// <exception cref="ArgumentNullException"><paramref name="catalog"/> is <see langword="null"/>.</exception>
    public void Load(AssetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var previous = SelectedId;
        _options.Clear();
        foreach (var asset in catalog.Items)
        {
            if (asset.Id.IsEmpty)
            {
                continue;
            }

            _options.Add(new AssetReferenceOption(
                asset.Id,
                asset.Kind,
                NameOf?.Invoke(asset.Id) ?? FormattableString.Invariant($"{asset.Kind} · {asset.Id.Value:D}")));
        }

        Selected = previous is { } id
            ? _options.FirstOrDefault(option => option.Id == id)
            : null;
    }

    /// <summary>Selects an identity when the picker offers it.</summary>
    /// <param name="id">The identity to select, or <see langword="null"/> to clear the selection.</param>
    public void Select(AssetId? id) =>
        Selected = id is { IsEmpty: false } value
            ? _options.FirstOrDefault(option => option.Id == value)
            : null;
}

/// <summary>One selectable map in a typed map picker.</summary>
/// <param name="Id">The map identity.</param>
/// <param name="Label">The display label.</param>
public sealed record MapReferenceOption(MapId Id, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>A typed picker over the draft maps.</summary>
public sealed class MapReferencePicker : ViewModelBase
{
    private readonly ObservableCollection<MapReferenceOption> _options = [];
    private MapReferenceOption? _selected;

    /// <summary>Creates a picker.</summary>
    /// <param name="label">The field label.</param>
    public MapReferencePicker(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Label = label;
    }

    /// <summary>The field label.</summary>
    public string Label { get; }

    /// <summary>The selectable maps, in catalog order.</summary>
    public IReadOnlyList<MapReferenceOption> Options => _options;

    /// <summary>The selected map, or <see langword="null"/> when none is selected.</summary>
    public MapReferenceOption? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>The selected identity, or <see langword="null"/> when none is selected.</summary>
    public MapId? SelectedId => _selected?.Id;

    /// <summary>Reloads the options from the draft maps.</summary>
    /// <param name="maps">The draft maps.</param>
    /// <exception cref="ArgumentNullException"><paramref name="maps"/> is <see langword="null"/>.</exception>
    /// <param name="text">The game text, to label options by name.</param>
    public void Load(IEnumerable<MapDefinition> maps, LocalizationSet? text = null)
    {
        ArgumentNullException.ThrowIfNull(maps);

        var previous = SelectedId;
        _options.Clear();
        foreach (var map in maps.OrderBy(static map => map.Id))
        {
            if (map.Id.IsEmpty)
            {
                continue;
            }

            _options.Add(new MapReferenceOption(
                map.Id,
                DefinitionLabel.For(map.Id.Value, map.Name, text)));
        }

        Selected = previous is { } id
            ? _options.FirstOrDefault(option => option.Id == id)
            : _options.FirstOrDefault();
    }

    /// <summary>Selects an identity when the picker offers it.</summary>
    /// <param name="id">The identity to select, or <see langword="null"/> to clear the selection.</param>
    public void Select(MapId? id) =>
        Selected = id is { IsEmpty: false } value
            ? _options.FirstOrDefault(option => option.Id == value)
            : null;
}
