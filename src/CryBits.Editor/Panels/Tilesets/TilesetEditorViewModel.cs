using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>
/// The Tilesets module: new tilesets, atlas preview, tile-grid authoring, and image usage.
/// </summary>
/// <remarks>
/// <para>
/// Tiles have the game's tile size, because a map draws them at that size.
/// </para>
/// <para>
/// A tileset is a definition, so creating, cutting and removing one can be undone. Files are imported and
/// removed in the assets module.
/// </para>
/// </remarks>
public sealed class TilesetEditorViewModel : EditorModuleViewModel, IDisposable
{
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private Guid? _shown;
    private bool _disposed;

    /// <summary>Creates the module.</summary>
    public TilesetEditorViewModel(EditorAssetImageSource images)
        : base("tilesets", "Tilesets", "Cut images into tiles and see where each asset is used.")
    {
        List = new TilesetList(images);
        Atlas = new TilesetAtlas(images);
        Usage = new TilesetUsage(images);
        Grid = new TilesetGridEditor(this);
        Creator = new TilesetCreator(this);
        Autotile = new AutotileEditor(this);
        AtlasClickedCommand = new RelayCommand(AtlasClicked);
        DeleteTilesetCommand = new AsyncRelayCommand(
            RequestDeleteAsync,
            () => Session is not null && SelectedTileset is not null,
            exception => Status = exception.Message
        );
        List.SelectionChanged += () =>
        {
            ShowSelection();
            OnPropertyChanged(nameof(SelectedTileset));
        };
    }

    /// <summary>The list of tilesets.</summary>
    public TilesetList List { get; }

    /// <summary>The picture and tiles of the selected tileset.</summary>
    public TilesetAtlas Atlas { get; }

    /// <summary>Cutting the selected tileset into tiles.</summary>
    public TilesetGridEditor Grid { get; }

    /// <summary>Making a tileset.</summary>
    public TilesetCreator Creator { get; }

    /// <summary>Where the image of the tileset is used.</summary>
    public TilesetUsage Usage { get; }

    /// <summary>The tilesets in the draft.</summary>
    public IReadOnlyList<TilesetListEntry> Tilesets => List.All;

    /// <summary>The selected tileset, or <see langword="null"/> when none is selected.</summary>
    public TilesetListEntry? SelectedTileset
    {
        get => List.Selected;
        set => List.Selected = value;
    }

    /// <summary>The heading of the selected tileset.</summary>
    public string Heading => SelectedTileset?.Label ?? "No tileset";

    /// <summary>The image and size of the selected tileset.</summary>
    public string Subtitle =>
        SelectedDefinition is { } tileset && Draft is not null
            ? FormattableString.Invariant(
                $"{Usage.Assets.FirstOrDefault(asset => asset.Id == tileset.Texture)?.Label} · {SelectedTileset!.Caption}"
            )
            : "Create a tileset from an image.";

    /// <summary>Whether a tileset is selected.</summary>
    public bool HasTileset => SelectedTileset is not null;

    /// <summary>The autotile rules of the selected tileset.</summary>
    public IReadOnlyList<AutotileRow> Autotiles { get; private set; } = [];

    /// <summary>Making and filling autotiles.</summary>
    public AutotileEditor Autotile { get; }

    /// <summary>What a click on the atlas does: 0 shows the tile, 1 fills an autotile pattern, 2 blocks or frees it.</summary>
    public int Mode
    {
        get;
        set
        {
            if (value >= 0 && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsAtlasMode));
                OnPropertyChanged(nameof(IsAutotileMode));
                OnPropertyChanged(nameof(IsCollisionMode));
            }
        }
    }

    /// <summary>Whether a click only shows the tile.</summary>
    public bool IsAtlasMode
    {
        get => Mode == 0;
        set => Mode = value ? 0 : Mode;
    }

    /// <summary>Whether a click fills the selected autotile pattern.</summary>
    public bool IsAutotileMode
    {
        get => Mode == 1;
        set => Mode = value ? 1 : Mode;
    }

    /// <summary>Whether a click blocks or frees the tile.</summary>
    public bool IsCollisionMode
    {
        get => Mode == 2;
        set => Mode = value ? 2 : Mode;
    }

    /// <summary>Runs after a tile of the atlas was clicked.</summary>
    public RelayCommand AtlasClickedCommand { get; }

    /// <summary>The command that removes the selected tileset.</summary>
    public AsyncRelayCommand DeleteTilesetCommand { get; }

    /// <summary>The atlas diagnostics of the selected tileset.</summary>
    public override IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    internal IProjectSession? Session { get; private set; }

    internal ContentSnapshot? Draft { get; private set; }

    internal TilesetDefinition? SelectedDefinition => TryGetSelected(out var tileset) ? tileset : null;

    /// <inheritdoc />
    public override bool Handles(DocumentPath path) =>
        path.Kind == DocumentKind.Definition && path.Type == ContentType.Of<TilesetDefinition>();

    /// <inheritdoc />
    public override void Reveal(DocumentPath path) => Select(path);

    /// <inheritdoc />
    public override string? NameOf(DocumentPath path) =>
        Draft is null || path.Type is not { } type ? null : DefinitionNames.Find(Draft, type, path.Id);

    private void AtlasClicked()
    {
        if (IsAutotileMode && Atlas.Selected is { } tile)
        {
            Autotile.Assign(tile.Index);
        }
        else if (IsCollisionMode && Atlas.Selected is { } picked)
        {
            ToggleBlocked(picked.Index);
        }
    }

    /// <summary>Blocks a tile of the selected tileset, or frees it.</summary>
    public void ToggleBlocked(int index)
    {
        if (SelectedDefinition is not { } tileset)
        {
            return;
        }

        var tiles = tileset.Tiles.Select(tile => tile.Index == index ? tile with { Blocked = !tile.Blocked } : tile);
        Stage(
            new UpdateDefinitionEdit<TilesetDefinition>(tileset.Id, tileset with { Tiles = [.. tiles] }),
            "Changed which tiles block. Tiles painted from now on follow."
        );
    }

    private async Task RequestDeleteAsync()
    {
        if (Draft is null || SelectedTileset is not { } selection)
        {
            return;
        }

        var usedBy = DefinitionNames.UsesOf(Draft, ContentType.Of<TilesetDefinition>(), selection.Id);
        if (await ConfirmDeleteAsync(selection.Label, "tileset", usedBy).ConfigureAwait(true))
        {
            DeleteTileset();
        }
    }

    /// <summary>Removes the selected tileset. Maps that painted with its image keep their tiles.</summary>
    public void DeleteTileset()
    {
        if (Session is null || SelectedTileset is not { } selection)
        {
            return;
        }

        Session.Apply(new RemoveDefinitionEdit<TilesetDefinition>(new ContentId<TilesetDefinition>(selection.Id)));
        Status = FormattableString.Invariant($"Removed the tileset {selection.Label}.");
        RaiseEditStaged();
    }

    /// <summary>Attaches a workspace session and reloads the draft.</summary>
    /// <param name="session">The session to edit through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public override void AttachSession(IProjectSession session)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!ReferenceEquals(Session, session))
        {
            DetachSession();
            Session = session;
            Session.StateChanged += OnSessionStateChanged;
        }

        Reload();
    }

    /// <summary>Detaches the current session, if any.</summary>
    public void DetachSession()
    {
        Session?.StateChanged -= OnSessionStateChanged;
        Session = null;
        Reload();
    }

    /// <summary>Selects the tileset a document path addresses.</summary>
    /// <param name="path">The document path to reveal.</param>
    /// <returns><see langword="true"/> when the path addresses a draft tileset.</returns>
    /// <remarks>
    /// The shell calls this from navigate-to-source so a tileset diagnostic opens the exact tileset.
    /// </remarks>
    public bool Select(DocumentPath path)
    {
        if (path.Kind != DocumentKind.Definition || path.Type != ContentType.Of<TilesetDefinition>())
        {
            return false;
        }

        var entry = Tilesets.FirstOrDefault(candidate => candidate.Id == path.Id);
        if (entry is null)
        {
            return false;
        }

        SelectedTileset = entry;
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachSession();
        List.Dispose();
        Atlas.Dispose();
    }

    internal void Report(string message) => Status = message;

    internal void Stage(WorkspaceEdit edit, string done)
    {
        if (Session is null)
        {
            return;
        }

        try
        {
            Session.Apply(edit);
            Status = done;
            RaiseEditStaged();
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
        }
    }

    internal void RefreshDiagnostics()
    {
        _diagnostics = TryGetSelected(out var tileset)
            ? [.. TilesetAtlasValidator.Validate(Grid.Candidate(tileset), Atlas.PageSize)]
            : [];
        OnPropertyChanged(nameof(EditorDiagnostics));
        RaiseDiagnosticsChanged();
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        Draft = Session is not null && Session.TryGetDraftSnapshot(out var snapshot) ? snapshot : null;
        List.Load(Draft);
        Usage.Load(Draft);
        Creator.Load(Draft, Usage.Assets);
        ShowSelection();
        OnPropertyChanged(nameof(Tilesets));
        OnPropertyChanged(nameof(SelectedTileset));
    }

    private void ShowSelection()
    {
        var tileset = SelectedDefinition;
        var texture = tileset?.Texture ?? default;
        var size =
            tileset is not null && Draft!.Assets.TryGet(texture, out var asset)
                ? new ImageSize(asset.Width, asset.Height)
                : ImageSize.Empty;

        // Another tileset starts on its own image again, not on the asset looked at before.
        if (tileset?.Id.Value != _shown)
        {
            _shown = tileset?.Id.Value;
            Usage.SelectedAsset = null;
        }

        if (Usage.SelectedAsset is null && tileset is not null)
        {
            Usage.SelectAsset(texture);
        }

        Atlas.ShowPage(texture, size);
        Grid.Load(tileset);
        Atlas.Show(tileset?.Tiles ?? []);
        Autotiles = tileset is null
            ? []
            :
            [
                .. tileset.Autotiles.Select(static autotile => new AutotileRow(
                    autotile.Name,
                    FormattableString.Invariant($"{autotile.Layout} · {autotile.Tiles.Length} tiles")
                )),
            ];
        OnPropertyChanged(nameof(Autotiles));
        Autotile.Load();
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(HasTileset));
        Grid.RaiseStates();
        DeleteTilesetCommand.RaiseCanExecuteChanged();
        RefreshDiagnostics();
    }

    private bool TryGetSelected([NotNullWhen(true)] out TilesetDefinition? tileset)
    {
        tileset = null;
        return Draft is not null
            && SelectedTileset is { } selection
            && Draft.Definitions.Tilesets.TryGet(new ContentId<TilesetDefinition>(selection.Id), out tileset);
    }
}
