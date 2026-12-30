using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;

namespace CryBits.Editor.Panels.Tilesets;

/// <summary>Cutting the selected tileset into tiles.</summary>
public sealed class TilesetGridEditor : ViewModelBase
{
    private readonly TilesetEditorViewModel _module;
    private ImmutableArray<TilesetTile> _pending = [];

    internal TilesetGridEditor(TilesetEditorViewModel module)
    {
        _module = module;
        GenerateGridCommand = new RelayCommand(GenerateGrid, () =>
            module.Atlas.PageSize is { Width: > 0, Height: > 0 }
        );
        ApplyGridCommand = new RelayCommand(ApplyGrid, () =>
            module.SelectedDefinition is not null && _pending.Length > 0
        );
    }

    /// <summary>The tile width used by the grid builder.</summary>
    public int TileWidth
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(PageTiles));
            }
        }
    } = 32;

    /// <summary>The tile height used by the grid builder.</summary>
    public int TileHeight
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(PageTiles));
            }
        }
    } = 32;

    /// <summary>How many tiles fit across and down the page.</summary>
    public string PageTiles =>
        Page is { Width: > 0 } size && TileWidth > 0 && TileHeight > 0
            ? FormattableString.Invariant($"{size.Width / TileWidth} × {size.Height / TileHeight}")
            : "-";

    private ImageSize Page => _module.Atlas.PageSize;

    /// <summary>The command that derives a tile grid from the page size.</summary>
    public RelayCommand GenerateGridCommand { get; }

    /// <summary>The command that stages the pending tile grid on the selected tileset.</summary>
    public RelayCommand ApplyGridCommand { get; }

    /// <summary>Generates a row-major tile grid from the selected page.</summary>
    public void GenerateGrid()
    {
        var page = Page;
        if (page.Width <= 0 || page.Height <= 0)
        {
            _module.Report("Select a tileset with a known texture page before generating a grid.");
            return;
        }

        if (TileWidth <= 0 || TileHeight <= 0)
        {
            _module.Report("The tile width and height must be positive.");
            return;
        }

        _pending = TileGridBuilder.Build(page, TileWidth, TileHeight);
        _module.Report(
            FormattableString.Invariant(
                $"Generated {_pending.Length} tile(s) of {TileWidth}×{TileHeight} from the {page.Width}×{page.Height} page."
            )
        );
        _module.Atlas.Show(_pending);
        _module.RefreshDiagnostics();
        RaiseStates();
    }

    /// <summary>Stages the pending tile grid on the selected tileset.</summary>
    public void ApplyGrid()
    {
        if (_module.SelectedDefinition is not { } tileset || _pending.Length == 0)
        {
            _module.Report("Select a tileset and generate a grid before applying it.");
            return;
        }

        var updated = Candidate(tileset);
        var blocking = TilesetAtlasValidator
            .Validate(updated, Page)
            .FirstOrDefault(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        if (blocking.Code is not null)
        {
            _module.Report(FormattableString.Invariant($"The tile grid was not staged: {blocking.Message}"));
            return;
        }

        _module.Stage(new UpdateDefinitionEdit<TilesetDefinition>(tileset.Id, updated), "Staged the tile grid.");
    }

    internal TilesetDefinition Candidate(TilesetDefinition tileset) =>
        tileset with
        {
            TileWidth = TileWidth,
            TileHeight = TileHeight,
            Tiles = _pending,
        };

    /// <summary>Takes over the grid of the selected tileset.</summary>
    internal void Load(TilesetDefinition? tileset)
    {
        _pending = tileset?.Tiles ?? [];
        TileWidth = tileset is { TileWidth: > 0 } ? tileset.TileWidth : TileWidth;
        TileHeight = tileset is { TileHeight: > 0 } ? tileset.TileHeight : TileHeight;
    }

    internal void RaiseStates()
    {
        OnPropertyChanged(nameof(PageTiles));
        GenerateGridCommand.RaiseCanExecuteChanged();
        ApplyGridCommand.RaiseCanExecuteChanged();
    }
}
