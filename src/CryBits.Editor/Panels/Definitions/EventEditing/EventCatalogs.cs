using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The things of the project an event can name, as the choice boxes list them.</summary>
public sealed class EventCatalogs(Func<AssetId, string?>? assetName)
{
    public const string NoPicture = "(no picture)";
    public const string ThePlayer = "The player";
    public const string MapMusic = "(the map's own music)";

    public ImmutableArray<AssetId> Pictures { get; private set; } = [];
    public ImmutableArray<AssetId> Sounds { get; private set; } = [];
    public ImmutableArray<AssetId> Tracks { get; private set; } = [];
    public ImmutableArray<ContentId<EventDefinition>> Shared { get; private set; } = [];
    public ImmutableArray<ContentId<ShopDefinition>> Shops { get; private set; } = [];
    public ImmutableArray<ContentId<BankDefinition>> Banks { get; private set; } = [];
    public ImmutableArray<ContentId<CraftingStationDefinition>> Stations { get; private set; } = [];
    public ImmutableArray<ContentId<CutsceneDefinition>> Scenes { get; private set; } = [];
    public ImmutableArray<ContentId<NpcDefinition>> Npcs { get; private set; } = [];
    public ImmutableArray<ContentId<VisualEffectDefinition>> Visuals { get; private set; } = [];
    public ImmutableArray<ContentId<LookDefinition>> Looks { get; private set; } = [];
    public ImmutableArray<ContentId<QuestDefinition>> Quests { get; private set; } = [];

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

    /// <summary>The NPCs a command can bring, remove, hide or show.</summary>
    public IReadOnlyList<string> NpcChoices { get; private set; } = [];

    /// <summary>The looks a command can give, with the class that offers each.</summary>
    public IReadOnlyList<string> LookChoices { get; private set; } = [];

    /// <summary>The quests a command can give or finish.</summary>
    public IReadOnlyList<string> QuestChoices { get; private set; } = [];

    /// <summary>Reads every list again from the draft.</summary>
    public void Read(ContentSnapshot? draft, Func<LocalizationKey, string> read)
    {
        var assets = draft?.Assets.Items ?? [];
        (Guid, string) Named(AssetDescriptor asset) =>
            (asset.Id.Value, assetName?.Invoke(asset.Id) ?? asset.Id.Value.ToString("D"));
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
        Pictures = [.. pictures.Select(static picture => new AssetId(picture.Item1))];
        Sounds = [.. sounds.Select(static sound => new AssetId(sound.Item1))];
        var tracks = assets
            .Where(static asset => asset.Kind == AssetKind.Music)
            .Select(Named)
            .OrderBy(static a => a.Item2)
            .ToList();
        Tracks = [.. tracks.Select(static track => new AssetId(track.Item1))];
        MusicChoices = [MapMusic, .. tracks.Select(static track => track.Item2)];
        PictureChoices = [NoPicture, .. pictures.Select(static picture => picture.Item2)];
        SoundChoices = [.. sounds.Select(static sound => sound.Item2)];

        var shops = (draft?.Definitions.Shops.Items ?? [])
            .Select(shop => (shop.Id, Name: read(shop.Name)))
            .OrderBy(static shop => shop.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Shops = [.. shops.Select(static shop => shop.Id)];
        ShopChoices = [.. shops.Select(static shop => shop.Name)];

        var banks = (draft?.Definitions.Get<BankDefinition>().Items ?? [])
            .Select(bank => (bank.Id, Name: read(bank.Name)))
            .OrderBy(static bank => bank.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Banks = [.. banks.Select(static bank => bank.Id)];
        BankChoices = [.. banks.Select(static bank => bank.Name)];
        var stations = (draft?.Definitions.Get<CraftingStationDefinition>().Items ?? [])
            .Select(station => (station.Id, Name: read(station.Name)))
            .OrderBy(static station => station.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Stations = [.. stations.Select(static station => station.Id)];
        StationChoices = [.. stations.Select(static station => station.Name)];

        var scenes = (draft?.Definitions.Get<CutsceneDefinition>().Items ?? [])
            .Select(scene => (scene.Id, Name: read(scene.Name)))
            .OrderBy(static scene => scene.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Scenes = [.. scenes.Select(static scene => scene.Id)];
        SceneChoices = [.. scenes.Select(static scene => scene.Name)];

        var npcs = (draft?.Definitions.Npcs.Items ?? [])
            .Select(npc => (npc.Id, Name: read(npc.Name)))
            .OrderBy(static npc => npc.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Npcs = [.. npcs.Select(static npc => npc.Id)];
        NpcChoices = [.. npcs.Select(static npc => npc.Name)];
        WhoChoices = [ThePlayer, .. npcs.Select(static npc => npc.Name)];
        PlaceChoices = [ThePlayer, "This event", .. npcs.Select(static npc => npc.Name)];

        var visuals = (draft?.Definitions.VisualEffects.Items ?? [])
            .Select(visual => (visual.Id, Name: read(visual.Name)))
            .OrderBy(static visual => visual.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Visuals = [.. visuals.Select(static visual => visual.Id)];
        VisualChoices = [.. visuals.Select(static visual => visual.Name)];

        var looks = (draft?.Definitions.Classes.Items ?? [])
            .SelectMany(owner => owner.Looks.Select(look => (look.Id, Name: $"{read(owner.Name)}: {read(look.Name)}")))
            .OrderBy(static look => look.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Looks = [.. looks.Select(static look => look.Id)];
        LookChoices = [.. looks.Select(static look => look.Name)];

        var quests = (draft?.Definitions.Quests.Items ?? [])
            .Select(quest => (quest.Id, Name: read(quest.Name)))
            .OrderBy(static quest => quest.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Quests = [.. quests.Select(static quest => quest.Id)];
        QuestChoices = [.. quests.Select(static quest => quest.Name)];
    }

    public string LookName(ContentId<LookDefinition> look) =>
        Looks.IndexOf(look) is var at && at >= 0 ? LookChoices[at] : "a missing look";

    public string QuestName(ContentId<QuestDefinition> quest) =>
        Quests.IndexOf(quest) is var at && at >= 0 ? QuestChoices[at] : "a missing quest";

    public string NpcName(ContentId<NpcDefinition> npc) =>
        Npcs.IndexOf(npc) is var at && at >= 0 ? NpcChoices[at] : "a missing NPC";

    /// <summary>Lists the other events a command may run.</summary>
    public void ReadShared(ContentSnapshot? draft, ContentId<EventDefinition>? self, Func<LocalizationKey, string> read)
    {
        var others = (draft?.Definitions.Events.Items ?? [])
            .Where(other => other.Id != self)
            .Select(other => (other.Id, Name: read(other.Name)))
            .OrderBy(static other => other.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Shared = [.. others.Select(static other => other.Id)];
        SharedChoices = [.. others.Select(static other => other.Name)];
    }
}
