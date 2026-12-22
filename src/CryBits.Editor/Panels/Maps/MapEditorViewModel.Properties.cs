using CryBits.Content.Assets;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.Rendering;
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;

namespace CryBits.Editor.Panels.Maps;

public sealed partial class MapEditorViewModel
{
    private ImmutableRecordAdapter? _mapProperties;
    private Guid _propertiesMapId;
    private AssetCatalog? _propertiesAssets;
    private bool _applyingPropertyEdit;

    /// <summary>
    /// The property-grid adapter for the open map, or <see langword="null"/> when no map is open.
    /// </summary>
    public ImmutableRecordAdapter? MapProperties => _mapProperties;

    private void ClearMapProperties()
    {
        if (_mapProperties is null && _propertiesMapId == Guid.Empty)
        {
            return;
        }

        _mapProperties = null;
        _propertiesMapId = Guid.Empty;
        _propertiesAssets = null;
        _applyingPropertyEdit = false;
        OnPropertyChanged(nameof(MapProperties));
    }

    private void RefreshMapProperties(AssetCatalog assets)
    {
        if (_map is not { } map)
        {
            ClearMapProperties();
            return;
        }

        var definition = map.Definition;
        var sameMap = _mapProperties is not null
            && _propertiesMapId == definition.Id.Value
            && ReferenceEquals(_propertiesAssets, assets);
        if (sameMap)
        {
            _mapProperties!.UpdateValue(definition);
            if (_applyingPropertyEdit)
            {
                return;
            }

            // Undo, redo, a map switch or an external change must rebuild the cells so they show
            // the record the workspace now holds.
            _mapProperties = CreateMapPropertiesAdapter(definition);
            OnPropertyChanged(nameof(MapProperties));
            return;
        }

        _mapProperties = CreateMapPropertiesAdapter(definition);
        _propertiesMapId = definition.Id.Value;
        _propertiesAssets = assets;
        OnPropertyChanged(nameof(MapProperties));
    }

    private ImmutableRecordAdapter CreateMapPropertiesAdapter(MapDefinition definition)
    {
        ReferenceChoice[] music = [.. MusicChoices.Select(choice => Choice(choice, withThumbnail: false))];
        ReferenceChoice[] fog = [.. FogChoices.Select(choice => Choice(choice, withThumbnail: true))];
        PropertyGridField[] fields =
        [
            new()
            {
                Name = "Name",
                DisplayName = "Name",
                Category = "General",
                Description = "The name players read when they enter the map.",
                ValueType = typeof(string),
                Getter = current => GameText.Read(_localization, ((MapDefinition)current).Name),
                Setter = (current, value) => ApplyMapName((MapDefinition)current, value),
            },
            new()
            {
                Name = "Width",
                DisplayName = "Width",
                Category = "General",
                Description = "The map width in tiles.",
                ValueType = typeof(int),
                Getter = static value => ((MapDefinition)value).Bounds.Width,
                Setter = (current, value) => ApplyMapWidth((MapDefinition)current, value),
                Attributes = [new RangeAttribute(1, LargestSide)],
            },
            new()
            {
                Name = "Height",
                DisplayName = "Height",
                Category = "General",
                Description = "The map height in tiles.",
                ValueType = typeof(int),
                Getter = static value => ((MapDefinition)value).Bounds.Height,
                Setter = (current, value) => ApplyMapHeight((MapDefinition)current, value),
                Attributes = [new RangeAttribute(1, LargestSide)],
            },
            new()
            {
                Name = "Music",
                DisplayName = "Music",
                Category = "Environment",
                Description = "The music that plays while players are on this map.",
                ValueType = typeof(ReferenceChoice),
                Getter = current => FindChoice(music, ((MapDefinition)current).Environment.Music),
                Setter = (current, value) => ApplyMapMusic((MapDefinition)current, value),
                Choices = music,
            },
            new()
            {
                Name = "AmbientLight",
                DisplayName = "Ambient light",
                Category = "Environment",
                Description = "Light added to the whole map; zero is unlit.",
                ValueType = typeof(int),
                Getter = static value => ((MapDefinition)value).Environment.AmbientLight,
                Setter = (current, value) => ApplyAmbientLight((MapDefinition)current, value),
                Attributes = [new RangeAttribute(0, int.MaxValue)],
            },
            new()
            {
                Name = "Weather",
                DisplayName = "Weather",
                Category = "Environment",
                Description = "The weather effect shown on this map.",
                ValueType = typeof(WeatherKind),
                Getter = static value => ((MapDefinition)value).Environment.Weather,
                Setter = (current, value) => ApplyWeather((MapDefinition)current, value),
            },
            new()
            {
                Name = "Fog",
                DisplayName = "Fog image",
                Category = "Environment",
                Description = "The image drawn over this map as fog.",
                ValueType = typeof(ReferenceChoice),
                Getter = current => FindChoice(fog, ((MapDefinition)current).Environment.FogTexture),
                Setter = (current, value) => ApplyMapFog((MapDefinition)current, value),
                Choices = fog,
            },
        ];

        return new ImmutableRecordAdapter(definition, fields);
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

    private static ReferenceChoice FindChoice(IReadOnlyList<ReferenceChoice> choices, AssetId? id)
    {
        if (id is not { } asset)
        {
            return choices.Count > 0 ? choices[0] : ReferenceChoice.None;
        }

        var key = asset.Value.ToString("D");
        return choices.FirstOrDefault(choice =>
                string.Equals(choice.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? new ReferenceChoice(key, FormattableString.Invariant($"Missing asset {Short(asset.Value)}"), null);
    }

    private MapDefinition ApplyMapName(MapDefinition definition, object? value)
    {
        var name = (value as string ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("A map needs a name.", nameof(value));
        }

        var (key, text) = GameText.Write(_localization, definition.Name, name, "map", "name");
        return ApplyMapEdits(definition, definition with { Name = key }, text);
    }

    private MapDefinition ApplyMapWidth(MapDefinition definition, object? value)
    {
        if (value is not int width)
        {
            throw new ArgumentException("Type the width in tiles.", nameof(value));
        }

        if (width is < 1 or > LargestSide)
        {
            throw new ArgumentException(
                FormattableString.Invariant($"A map is 1 to {LargestSide} tiles wide."),
                nameof(value));
        }

        return ApplyMapEdits(
            definition,
            definition with
            {
                Bounds = new TileRect(definition.Bounds.X, definition.Bounds.Y, width, definition.Bounds.Height),
            },
            text: null);
    }

    private MapDefinition ApplyMapHeight(MapDefinition definition, object? value)
    {
        if (value is not int height)
        {
            throw new ArgumentException("Type the height in tiles.", nameof(value));
        }

        if (height is < 1 or > LargestSide)
        {
            throw new ArgumentException(
                FormattableString.Invariant($"A map is 1 to {LargestSide} tiles tall."),
                nameof(value));
        }

        return ApplyMapEdits(
            definition,
            definition with
            {
                Bounds = new TileRect(definition.Bounds.X, definition.Bounds.Y, definition.Bounds.Width, height),
            },
            text: null);
    }

    private MapDefinition ApplyMapMusic(MapDefinition definition, object? value)
    {
        var asset = AssetFromChoice(value, MusicChoices, "music");
        return ApplyMapEdits(
            definition,
            definition with
            {
                Environment = definition.Environment with { Music = asset },
            },
            text: null);
    }

    private MapDefinition ApplyAmbientLight(MapDefinition definition, object? value)
    {
        if (value is not int light)
        {
            throw new ArgumentException("Type the ambient light as a whole number.", nameof(value));
        }

        if (light < 0)
        {
            throw new ArgumentException("Ambient light cannot be negative.", nameof(value));
        }

        return ApplyMapEdits(
            definition,
            definition with
            {
                Environment = definition.Environment with { AmbientLight = light },
            },
            text: null);
    }

    private MapDefinition ApplyWeather(MapDefinition definition, object? value)
    {
        if (value is not WeatherKind weather || !Enum.IsDefined(weather))
        {
            throw new ArgumentException("Choose a known weather.", nameof(value));
        }

        return ApplyMapEdits(
            definition,
            definition with
            {
                Environment = definition.Environment with { Weather = weather },
            },
            text: null);
    }

    private MapDefinition ApplyMapFog(MapDefinition definition, object? value)
    {
        var asset = AssetFromChoice(value, FogChoices, "fog image");
        return ApplyMapEdits(
            definition,
            definition with
            {
                Environment = definition.Environment with { FogTexture = asset },
            },
            text: null);
    }

    private static AssetId? AssetFromChoice(
        object? value,
        IReadOnlyList<MapAssetChoice> choices,
        string label)
    {
        if (value is not ReferenceChoice choice)
        {
            throw new ArgumentException(FormattableString.Invariant($"Choose a {label}."), nameof(value));
        }

        if (choice.IsNone)
        {
            return null;
        }

        if (!Guid.TryParse(choice.Id, out var id))
        {
            throw new ArgumentException(FormattableString.Invariant($"The {label} has no valid identity."), nameof(value));
        }

        var asset = new AssetId(id);
        if (!choices.Any(candidate => candidate.Id == asset))
        {
            throw new ArgumentException(
                FormattableString.Invariant($"Choose a {label} from the game's assets."),
                nameof(value));
        }

        return asset;
    }

    private MapDefinition ApplyMapEdits(
        MapDefinition current,
        MapDefinition updated,
        WorkspaceEdit? text)
    {
        if (_session is null)
        {
            throw new InvalidOperationException("Open a project before editing map properties.");
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        if (text is not null)
        {
            edits.Add(text);
        }

        if (updated != current)
        {
            edits.Add(new SetMapEdit(current.Id, updated));
        }

        if (edits.Count == 0)
        {
            return current;
        }

        _applyingPropertyEdit = true;
        try
        {
            if (edits.Count == 1)
            {
                _session.Apply(edits[0]);
            }
            else
            {
                _session.ApplyAll(edits);
            }
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            throw;
        }
        finally
        {
            _applyingPropertyEdit = false;
        }

        Status = "Edit staged.";
        return updated;
    }
}
