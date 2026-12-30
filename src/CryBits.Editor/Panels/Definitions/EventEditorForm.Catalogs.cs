using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    private const string NoPicture = "(no picture)";
    private const string ThePlayer = "The player";
    private const string MapMusic = "(the map's own music)";

    // The order of the direction box; "towards" is offered only to a face command, last.
    private static readonly Direction[] Ways = [Direction.Up, Direction.Down, Direction.Left, Direction.Right];
    private DefinitionListColumn ConditionList => RuleLists.Conditions("Conditions", "Only when", _vocabulary);
    private DefinitionListColumn EffectList => RuleLists.Effects("Effects", "Then", _vocabulary);
    private ContentVocabulary _vocabulary = ContentVocabulary.BuiltIn;

    /// <summary>The pictures a page can show.</summary>
    public IReadOnlyList<string> PictureChoices { get; private set; } = [NoPicture];

    /// <summary>The sounds a command can play.</summary>
    public IReadOnlyList<string> SoundChoices { get; private set; } = [];

    /// <summary>The other events, which a command can call.</summary>
    public IReadOnlyList<string> SharedChoices { get; private set; } = [];

    /// <summary>The shops a command can open.</summary>
    public IReadOnlyList<string> ShopChoices { get; private set; } = [];

    /// <summary>The banks a command can open.</summary>
    public IReadOnlyList<string> BankChoices { get; private set; } = [];

    /// <summary>The crafting places a command can open.</summary>
    public IReadOnlyList<string> StationChoices { get; private set; } = [];

    /// <summary>The cutscenes a command can play.</summary>
    public IReadOnlyList<string> SceneChoices { get; private set; } = [];

    /// <summary>Who a walk or face command can move: the player, or a kind of NPC.</summary>
    public IReadOnlyList<string> WhoChoices { get; private set; } = [ThePlayer];

    /// <summary>What a music command can play; the first is the map's own.</summary>
    public IReadOnlyList<string> MusicChoices { get; private set; } = [MapMusic];

    /// <summary>The visual effects a command can show.</summary>
    public IReadOnlyList<string> VisualChoices { get; private set; } = [];

    /// <summary>Where an effect can play: on the player, the event, or a kind of NPC.</summary>
    public IReadOnlyList<string> PlaceChoices { get; private set; } = [ThePlayer];

    private void UpdateDraft(ContentSnapshot? draft)
    {
        _draft = draft;
        _rules.Sync(draft, null, sameId: true);
        ConditionColumns = [.. ConditionList.NestedColumns.Select(_rules.GridColumn)];
        EffectColumns = [.. EffectList.NestedColumns.Select(_rules.GridColumn)];

        var assets = draft?.Assets.Items ?? [];
        (Guid, string) Named(AssetDescriptor asset) =>
            (asset.Id.Value, _assetName?.Invoke(asset.Id) ?? asset.Id.Value.ToString("D"));
        var pictures = assets
            .Where(static asset => asset.Kind == AssetKind.Texture)
            .Select(Named)
            .OrderBy(static a => a.Item2)
            .ToList();
        var sounds = assets
            .Where(static asset => asset.Kind == AssetKind.Sound)
            .Select(Named)
            .OrderBy(static a => a.Item2)
            .ToList();
        _pictures = [.. pictures.Select(static picture => new AssetId(picture.Item1))];
        _sounds = [.. sounds.Select(static sound => new AssetId(sound.Item1))];
        var tracks = assets
            .Where(static asset => asset.Kind == AssetKind.Music)
            .Select(Named)
            .OrderBy(static a => a.Item2)
            .ToList();
        _tracks = [.. tracks.Select(static track => new AssetId(track.Item1))];
        MusicChoices = [MapMusic, .. tracks.Select(static track => track.Item2)];
        PictureChoices = [NoPicture, .. pictures.Select(static picture => picture.Item2)];
        SoundChoices = [.. sounds.Select(static sound => sound.Item2)];

        var shops = (draft?.Definitions.Shops.Items ?? [])
            .Select(shop => (shop.Id, Name: Read(shop.Name)))
            .OrderBy(static shop => shop.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _shops = [.. shops.Select(static shop => shop.Id)];
        ShopChoices = [.. shops.Select(static shop => shop.Name)];

        var banks = (draft?.Definitions.Get<BankDefinition>().Items ?? [])
            .Select(bank => (bank.Id, Name: Read(bank.Name)))
            .OrderBy(static bank => bank.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _banks = [.. banks.Select(static bank => bank.Id)];
        BankChoices = [.. banks.Select(static bank => bank.Name)];
        var stations = (draft?.Definitions.Get<CraftingStationDefinition>().Items ?? [])
            .Select(station => (station.Id, Name: Read(station.Name)))
            .OrderBy(static station => station.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _stations = [.. stations.Select(static station => station.Id)];
        StationChoices = [.. stations.Select(static station => station.Name)];

        var scenes = (draft?.Definitions.Get<CutsceneDefinition>().Items ?? [])
            .Select(scene => (scene.Id, Name: Read(scene.Name)))
            .OrderBy(static scene => scene.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _scenes = [.. scenes.Select(static scene => scene.Id)];
        SceneChoices = [.. scenes.Select(static scene => scene.Name)];

        var npcs = (draft?.Definitions.Npcs.Items ?? [])
            .Select(npc => (npc.Id, Name: Read(npc.Name)))
            .OrderBy(static npc => npc.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _npcs = [.. npcs.Select(static npc => npc.Id)];
        NpcChoices = [.. npcs.Select(static npc => npc.Name)];
        WhoChoices = [ThePlayer, .. npcs.Select(static npc => npc.Name)];
        PlaceChoices = [ThePlayer, "This event", .. npcs.Select(static npc => npc.Name)];

        var visuals = (draft?.Definitions.VisualEffects.Items ?? [])
            .Select(visual => (visual.Id, Name: Read(visual.Name)))
            .OrderBy(static visual => visual.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _visuals = [.. visuals.Select(static visual => visual.Id)];
        VisualChoices = [.. visuals.Select(static visual => visual.Name)];
        ReadCharacterChoices();
    }
}
