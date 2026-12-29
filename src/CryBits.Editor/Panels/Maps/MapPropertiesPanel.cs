using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;
using CryBits.Rendering.Assets;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The property grid of the open map, built from the map record and its form metadata.</summary>
public sealed class MapPropertiesPanel : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly IAssetImageSource _assetImages;

    internal MapPropertiesPanel(MapDraft draft, IAssetImageSource assetImages)
    {
        _draft = draft;
        _assetImages = assetImages;
    }

    private Guid _propertiesMapId;
    private AssetCatalog? _propertiesAssets;
    private bool _applyingPropertyEdit;

    /// <summary>
    /// The property-grid adapter for the open map, or <see langword="null"/> when no map is open.
    /// </summary>
    public ImmutableRecordAdapter? Adapter { get; private set; }

    internal void Clear()
    {
        if (Adapter is null && _propertiesMapId == Guid.Empty)
        {
            return;
        }

        Adapter = null;
        _propertiesMapId = Guid.Empty;
        _propertiesAssets = null;
        _applyingPropertyEdit = false;
        OnPropertyChanged(nameof(Adapter));
    }

    internal void Refresh(AssetCatalog assets)
    {
        if (_draft.Map is not { } map)
        {
            Clear();
            return;
        }

        var definition = map.Definition;
        var sameMap =
            Adapter is not null
            && _propertiesMapId == definition.Id.Value
            && ReferenceEquals(_propertiesAssets, assets);
        if (sameMap)
        {
            Adapter!.UpdateValue(definition);
            if (_applyingPropertyEdit)
            {
                return;
            }

            // Undo, redo, a map switch or an external change must rebuild the cells so they show
            // the record the workspace now holds.
            Adapter = CreateMapPropertiesAdapter(definition);
            OnPropertyChanged(nameof(Adapter));
            return;
        }

        Adapter = CreateMapPropertiesAdapter(definition);
        _propertiesMapId = definition.Id.Value;
        _propertiesAssets = assets;
        OnPropertyChanged(nameof(Adapter));
    }

    /// <summary>The music files of the game.</summary>
    public IReadOnlyList<MapAssetChoice> MusicChoices { get; private set; } = [];

    /// <summary>The sounds a map can play.</summary>
    public IReadOnlyList<MapAssetChoice> SoundChoices { get; private set; } = [];

    /// <summary>The images that can be drawn as fog.</summary>
    public IReadOnlyList<MapAssetChoice> FogChoices { get; private set; } = [];

    /// <summary>Rebuilds the asset choices the map property pickers offer.</summary>
    internal void LoadChoices(AssetCatalog assets)
    {
        MusicChoices = Choices(assets, static kind => kind == AssetKind.Music);
        SoundChoices = Choices(assets, static kind => kind is AssetKind.Sound or AssetKind.Music);
        FogChoices = Choices(assets, static kind => kind == AssetKind.Texture);
        OnPropertyChanged(nameof(MusicChoices));
        OnPropertyChanged(nameof(SoundChoices));
        OnPropertyChanged(nameof(FogChoices));
    }

    private IReadOnlyList<MapAssetChoice> Choices(AssetCatalog assets, Func<AssetKind, bool> wanted) =>
        [
            new MapAssetChoice(null, "None"),
            .. assets
                .Items.Where(asset => wanted(asset.Kind))
                .Select(asset => new MapAssetChoice(
                    asset.Id,
                    _draft.AssetName?.Invoke(asset.Id) ?? asset.Id.Value.ToString("D")
                )),
        ];

    private ImmutableRecordAdapter CreateMapPropertiesAdapter(MapDefinition definition)
    {
        var references = new FormReferenceChoices(
            () => _draft.Session is { } session && session.TryGetDraftSnapshot(out var snapshot) ? snapshot : null,
            _draft.AssetName,
            assetId => _assetImages is EditorAssetImageSource images ? images.FileOf(assetId) : null,
            MapReferenceChoices
        );
        var builder = new DefinitionFormFields(() => _draft.Localization, StageMap, references);
        var fields = RecordFields
            .Of(typeof(MapDefinition))
            .Where(static field => field.Name is not ("Bounds.X" or "Bounds.Y"))
            .Select(field =>
                field.Name switch
                {
                    "Bounds.Width" => field with { Name = "Width", DisplayName = "Width" },
                    "Bounds.Height" => field with { Name = "Height", DisplayName = "Height" },
                    _ => field,
                }
            )
            .Select(builder.BuildField)
            .Select(field =>
                field.Name switch
                {
                    "Width" => ConstrainMapSide(field, "width"),
                    "Height" => ConstrainMapSide(field, "height"),
                    _ => field,
                }
            );
        return new ImmutableRecordAdapter(definition, fields);
    }

    private ReferenceChoice[]? MapReferenceChoices(DefinitionFieldSpec spec)
    {
        if (spec.ReferenceKind != DefinitionReferenceKind.Asset)
        {
            return null;
        }

        var choices = spec.Name switch
        {
            "Environment.Music" => MusicChoices,
            "Environment.AmbientSound" or "Environment.StepSound" => SoundChoices,
            "Environment.FogTexture" or "Minimap.Picture" => FogChoices,
            _ => null,
        };
        if (choices is null)
        {
            return null;
        }

        var withThumbnail = spec.Name is "Environment.FogTexture" or "Minimap.Picture";
        return
        [
            ReferenceChoice.None,
            .. choices.Where(static choice => choice.Id is not null).Select(choice => Choice(choice, withThumbnail)),
        ];
    }

    private ReferenceChoice Choice(MapAssetChoice choice, bool withThumbnail)
    {
        string? thumbnail = null;
        if (withThumbnail && choice.Id is { } id && _assetImages is EditorAssetImageSource images)
        {
            thumbnail = images.FileOf(id);
        }

        return new ReferenceChoice(choice.Id?.Value.ToString("D"), choice.Label, thumbnail);
    }

    private static PropertyGridField ConstrainMapSide(PropertyGridField field, string side)
    {
        var setter = field.Setter;
        if (setter is null)
        {
            return field;
        }

        return field with
        {
            Setter = (current, value) =>
            {
                if (value is not int number)
                {
                    throw new ArgumentException(
                        FormattableString.Invariant($"Type the {side} in tiles."),
                        nameof(value)
                    );
                }

                if (number is < 1 or > MapText.LargestSide)
                {
                    throw new ArgumentException(
                        FormattableString.Invariant($"A map is 1 to {MapText.LargestSide} tiles {side}."),
                        nameof(value)
                    );
                }

                return setter(current, number);
            },
        };
    }

    private MapDefinition StageMap(DefinitionFieldSpec spec, object current, object next, List<WorkspaceEdit> extra)
    {
        if (current is not MapDefinition currentMap || next is not MapDefinition nextMap)
        {
            throw new InvalidOperationException("A map property edits a map definition.");
        }

        if ((ReferenceEquals(currentMap, nextMap) || ContentEquality.AreEqual(currentMap, nextMap)) && extra.Count == 0)
        {
            return currentMap;
        }

        if (_draft.Session is null)
        {
            throw new InvalidOperationException("Open a project before editing map properties.");
        }

        var edits = new List<WorkspaceEdit>(extra.Count + 1);
        edits.AddRange(extra);
        if (!ContentEquality.AreEqual(currentMap, nextMap))
        {
            edits.Add(new SetMapEdit(currentMap.Id, nextMap));
        }

        if (edits.Count == 0)
        {
            return currentMap;
        }

        _applyingPropertyEdit = true;
        try
        {
            if (edits.Count == 1)
            {
                _draft.Session.Apply(edits[0]);
            }
            else
            {
                _draft.Session.ApplyAll(edits);
            }
        }
        catch (ArgumentException exception)
        {
            _draft.Report(exception.Message);
            throw new ArgumentException(exception.Message, spec.Name, exception);
        }
        finally
        {
            _applyingPropertyEdit = false;
        }

        _draft.Report("Edit staged.");
        return nextMap;
    }
}
