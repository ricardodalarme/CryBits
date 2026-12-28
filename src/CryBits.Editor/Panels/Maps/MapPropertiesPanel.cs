using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.Rendering;
using CryBits.Editor.ViewModels;
using CryBits.Rendering.Assets;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The property grid of the open map.</summary>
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
        ReferenceChoice[] music = [.. MusicChoices.Select(choice => Choice(choice, withThumbnail: false))];
        ReferenceChoice[] fog = [.. FogChoices.Select(choice => Choice(choice, withThumbnail: true))];
        ReferenceChoice[] sounds = [.. SoundChoices.Select(choice => Choice(choice, withThumbnail: false))];
        ReferenceChoice[] weathers =
        [
            ReferenceChoice.None,
            .. _draft.Definitions.Weathers.Items.Select(weather => new ReferenceChoice(
                weather.Id.Value.ToString("D"),
                GameText.Read(_draft.Localization, weather.Name),
                null
            )),
        ];
        PropertyGridField[] fields =
        [
            new()
            {
                Name = "Name",
                DisplayName = "Name",
                Category = "General",
                Description = "The name players read when they enter the map.",
                ValueType = typeof(string),
                Getter = current => GameText.Read(_draft.Localization, ((MapDefinition)current).Name),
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
                Attributes = [new RangeAttribute(1, MapText.LargestSide)],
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
                Attributes = [new RangeAttribute(1, MapText.LargestSide)],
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
                Name = "Darkness",
                DisplayName = "Darkness",
                Category = "Environment",
                Description =
                    "How dark the map is, from 0 (daylight) to 100 (black). Tile lights and players open holes in it.",
                ValueType = typeof(int),
                Getter = static value => ((MapDefinition)value).Environment.Darkness,
                Setter = (current, value) => ApplyDarkness((MapDefinition)current, value),
                Attributes = [new RangeAttribute(0, MapEnvironment.MaxDarkness)],
            },
            new()
            {
                Name = "Weather",
                DisplayName = "Weather",
                Category = "Sky",
                Description = "The weather of this map. Make and change weathers in Definitions.",
                ValueType = typeof(ReferenceChoice),
                Getter = current => FindWeather(weathers, ((MapDefinition)current).Environment.Weather),
                Setter = (current, value) =>
                    ApplyEnvironment((MapDefinition)current, environment =>
                        environment with
                        {
                            Weather = WeatherFromChoice(value),
                        }
                    ),
                Choices = weathers,
            },
            new()
            {
                Name = "WeatherChance",
                DisplayName = "Weather chance",
                Category = "Sky",
                Description = "How often the weather is there, in percent. The sky changes every three minutes.",
                ValueType = typeof(int),
                Getter = static value => ((MapDefinition)value).Environment.WeatherChance,
                Setter = (current, value) =>
                    ApplyEnvironment((MapDefinition)current, environment =>
                        environment with
                        {
                            WeatherChance = Percent(value),
                        }
                    ),
                Attributes = [new RangeAttribute(0, 100)],
            },
            new()
            {
                Name = "Indoors",
                DisplayName = "Indoors",
                Category = "Sky",
                Description =
                    "A map under a roof has no weather and no daylight. For one house on a map, add an Indoors area.",
                ValueType = typeof(bool),
                Getter = static value => ((MapDefinition)value).Environment.Indoors,
                Setter = (current, value) =>
                    ApplyEnvironment((MapDefinition)current, environment =>
                        environment with
                        {
                            Indoors = value is true,
                        }
                    ),
            },
            new()
            {
                Name = "AmbientSound",
                DisplayName = "Ambient sound",
                Category = "Sound",
                Description = "A sound that repeats while players are on this map, such as wind or water.",
                ValueType = typeof(ReferenceChoice),
                Getter = current => FindChoice(sounds, ((MapDefinition)current).Environment.AmbientSound),
                Setter = (current, value) =>
                    ApplyEnvironment((MapDefinition)current, environment =>
                        environment with
                        {
                            AmbientSound = AssetFromChoice(value, SoundChoices, "sound"),
                        }
                    ),
                Choices = sounds,
            },
            new()
            {
                Name = "StepSound",
                DisplayName = "Step sound",
                Category = "Sound",
                Description = "The sound of a step on this map. Empty uses the game's step sound.",
                ValueType = typeof(ReferenceChoice),
                Getter = current => FindChoice(sounds, ((MapDefinition)current).Environment.StepSound),
                Setter = (current, value) =>
                    ApplyEnvironment((MapDefinition)current, environment =>
                        environment with
                        {
                            StepSound = AssetFromChoice(value, SoundChoices, "sound"),
                        }
                    ),
                Choices = sounds,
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
            new()
            {
                Name = "FogOpacity",
                DisplayName = "Fog thickness",
                Category = "Environment",
                Description = "How much the fog image hides, from 0 to 100.",
                ValueType = typeof(int),
                Getter = static value => ((MapDefinition)value).Environment.FogOpacity,
                Setter = (current, value) =>
                    ApplyEnvironment((MapDefinition)current, environment =>
                        environment with
                        {
                            FogOpacity = Percent(value),
                        }
                    ),
                Attributes = [new RangeAttribute(0, 100)],
            },
            new()
            {
                Name = "ShowMinimap",
                DisplayName = "Show minimap",
                Category = "Minimap",
                Description = "Show the small map in the corner while players are on this map.",
                ValueType = typeof(bool),
                Getter = static value => ((MapDefinition)value).Minimap.Enabled,
                Setter = (current, value) =>
                    ApplyMinimap((MapDefinition)current, minimap => minimap with { Enabled = value is true }),
            },
            new()
            {
                Name = "MinimapFog",
                DisplayName = "Fog on unvisited places",
                Category = "Minimap",
                Description = "Cover the parts of this map a character has not been to, on the minimap and the map.",
                ValueType = typeof(bool),
                Getter = static value => ((MapDefinition)value).Minimap.Fog,
                Setter = (current, value) =>
                    ApplyMinimap((MapDefinition)current, minimap => minimap with { Fog = value is true }),
            },
            new()
            {
                Name = "MinimapPicture",
                DisplayName = "Minimap picture",
                Category = "Minimap",
                Description = "An image drawn on the minimap instead of the map's tiles. Empty draws the map itself.",
                ValueType = typeof(ReferenceChoice),
                Getter = current => FindChoice(fog, ((MapDefinition)current).Minimap.Picture),
                Setter = (current, value) =>
                    ApplyMinimap((MapDefinition)current, minimap =>
                        minimap with
                        {
                            Picture = AssetFromChoice(value, FogChoices, "minimap picture"),
                        }
                    ),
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

    private static ReferenceChoice FindChoice(ReferenceChoice[] choices, AssetId? id)
    {
        if (id is not { } asset)
        {
            return choices.Length > 0 ? choices[0] : ReferenceChoice.None;
        }

        var key = asset.Value.ToString("D");
        return choices.FirstOrDefault(choice => string.Equals(choice.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? new ReferenceChoice(
                key,
                FormattableString.Invariant($"Missing asset {MapText.Short(asset.Value)}"),
                null
            );
    }

    private MapDefinition ApplyMapName(MapDefinition definition, object? value)
    {
        var name = (value as string ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("A map needs a name.", nameof(value));
        }

        var (key, text) = GameText.Write(_draft.Localization, definition.Name, name, "map", "name");
        return ApplyMapEdits(definition, definition with { Name = key }, text);
    }

    private MapDefinition ApplyMapWidth(MapDefinition definition, object? value)
    {
        if (value is not int width)
        {
            throw new ArgumentException("Type the width in tiles.", nameof(value));
        }

        if (width is < 1 or > MapText.LargestSide)
        {
            throw new ArgumentException(
                FormattableString.Invariant($"A map is 1 to {MapText.LargestSide} tiles wide."),
                nameof(value)
            );
        }

        return ApplyMapEdits(
            definition,
            definition with
            {
                Bounds = new TileRect(definition.Bounds.X, definition.Bounds.Y, width, definition.Bounds.Height),
            },
            text: null
        );
    }

    private MapDefinition ApplyMapHeight(MapDefinition definition, object? value)
    {
        if (value is not int height)
        {
            throw new ArgumentException("Type the height in tiles.", nameof(value));
        }

        if (height is < 1 or > MapText.LargestSide)
        {
            throw new ArgumentException(
                FormattableString.Invariant($"A map is 1 to {MapText.LargestSide} tiles tall."),
                nameof(value)
            );
        }

        return ApplyMapEdits(
            definition,
            definition with
            {
                Bounds = new TileRect(definition.Bounds.X, definition.Bounds.Y, definition.Bounds.Width, height),
            },
            text: null
        );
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
            text: null
        );
    }

    private MapDefinition ApplyDarkness(MapDefinition definition, object? value)
    {
        if (value is not int darkness || darkness is < 0 or > MapEnvironment.MaxDarkness)
        {
            throw new ArgumentException("Type a darkness from 0 (daylight) to 100 (black).", nameof(value));
        }

        return ApplyMapEdits(
            definition,
            definition with
            {
                Environment = definition.Environment with { Darkness = darkness },
            },
            text: null
        );
    }

    private MapDefinition ApplyEnvironment(MapDefinition definition, Func<MapEnvironment, MapEnvironment> change) =>
        ApplyMapEdits(definition, definition with { Environment = change(definition.Environment) }, text: null);

    private MapDefinition ApplyMinimap(MapDefinition definition, Func<MapMinimap, MapMinimap> change) =>
        ApplyMapEdits(definition, definition with { Minimap = change(definition.Minimap) }, text: null);

    private static int Percent(object? value) =>
        value is int percent && percent is >= 0 and <= 100
            ? percent
            : throw new ArgumentException("Type a number from 0 to 100.", nameof(value));

    private static ContentId<WeatherDefinition>? WeatherFromChoice(object? value)
    {
        if (value is not ReferenceChoice choice)
        {
            throw new ArgumentException("Choose a weather.", nameof(value));
        }

        return Guid.TryParse(choice.Id, out var id) ? new ContentId<WeatherDefinition>(id) : null;
    }

    private static ReferenceChoice FindWeather(ReferenceChoice[] choices, ContentId<WeatherDefinition>? id)
    {
        if (id is not { } weather)
        {
            return choices[0];
        }

        var key = weather.Value.ToString("D");
        return choices.FirstOrDefault(choice => string.Equals(choice.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? new ReferenceChoice(
                key,
                FormattableString.Invariant($"Missing weather {MapText.Short(weather.Value)}"),
                null
            );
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
            text: null
        );
    }

    private static AssetId? AssetFromChoice(object? value, IReadOnlyList<MapAssetChoice> choices, string label)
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
            throw new ArgumentException(
                FormattableString.Invariant($"The {label} has no valid identity."),
                nameof(value)
            );
        }

        var asset = new AssetId(id);
        if (!choices.Any(candidate => candidate.Id == asset))
        {
            throw new ArgumentException(
                FormattableString.Invariant($"Choose a {label} from the game's assets."),
                nameof(value)
            );
        }

        return asset;
    }

    private MapDefinition ApplyMapEdits(MapDefinition current, MapDefinition updated, WorkspaceEdit? text)
    {
        if (_draft.Session is null)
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
            throw;
        }
        finally
        {
            _applyingPropertyEdit = false;
        }

        _draft.Report("Edit staged.");
        return updated;
    }
}
