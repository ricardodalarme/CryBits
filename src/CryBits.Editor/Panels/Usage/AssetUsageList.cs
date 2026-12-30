using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;

namespace CryBits.Editor.Panels.Usage;

/// <summary>One document that uses something.</summary>
/// <param name="Name">The name the author knows it by.</param>
/// <param name="Kind">What it is, such as a map.</param>
/// <param name="Open">Goes to the document.</param>
public sealed record UsageRow(string Name, string Kind, RelayCommand Open)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>The documents of the draft that use one image or sound.</summary>
public sealed class AssetUsageList : ViewModelBase, IUsageRows
{
    private ContentSnapshot _draft = ContentSnapshot.Empty;
    private AssetUsageIndex _index = AssetUsageIndex.Build(ContentSnapshot.Empty);
    private AssetId? _asset;

    /// <summary>Opens a document in the module that edits it.</summary>
    public Action<DocumentPath>? OpenDocument { get; set; }

    /// <summary>The references as the author reads them, one per document.</summary>
    public IReadOnlyList<UsageRow> Rows { get; private set; } = [];

    /// <summary>How many documents use the asset.</summary>
    public int Count => Rows.Count;

    internal void Load(ContentSnapshot? draft)
    {
        _draft = draft ?? ContentSnapshot.Empty;
        _index = AssetUsageIndex.Build(_draft);
        Refresh();
    }

    internal void Show(AssetId? asset)
    {
        _asset = asset;
        Refresh();
    }

    private void Refresh()
    {
        AssetUsage[] usages = _asset is { } asset ? [.. _index.UsageFor(asset)] : [];
        Rows = [.. usages.DistinctBy(static usage => usage.Path).Select(Row)];
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(Count));
    }

    private UsageRow Row(AssetUsage usage) =>
        new(
            NameOf(usage.Path) ?? usage.Description,
            usage.Kind,
            new RelayCommand(() => OpenDocument?.Invoke(usage.Path))
        );

    private string? NameOf(DocumentPath path)
    {
        if (path.Kind == DocumentKind.Definition && path.Type is { } type)
        {
            return DefinitionNames.Find(_draft, type, path.Id);
        }

        return
            path.Kind is DocumentKind.Map or DocumentKind.MapChunk
            && _draft.Maps.TryGet(new MapId(path.Id), out var map)
            ? _draft.Localization.Get(map.Definition.Name)
            : null;
    }
}
