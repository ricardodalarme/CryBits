using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Assets;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Everything one authoring workspace contributes before assets and bundles are compiled.
/// </summary>
/// <param name="Classes">The mapped classes.</param>
/// <param name="Items">The mapped items.</param>
/// <param name="Npcs">The mapped NPCs.</param>
/// <param name="Shops">The mapped shops.</param>
/// <param name="Tilesets">The mapped tilesets.</param>
/// <param name="Dialogues">The mapped dialogues.</param>
/// <param name="Quests">The mapped quests.</param>
/// <param name="Stats">The mapped stats.</param>
/// <param name="Vitals">The mapped vitals.</param>
/// <param name="EquipmentSlots">The mapped equipment slots.</param>
/// <param name="ItemCategories">The mapped item categories.</param>
/// <param name="DamageTypes">The mapped damage types.</param>
/// <param name="Rarities">The mapped rarities.</param>
/// <param name="Weathers">The mapped weathers.</param>
/// <param name="Variables">The mapped variables.</param>
/// <param name="Statuses">The mapped status effects.</param>
/// <param name="Spells">The mapped spells.</param>
/// <param name="LootTables">The mapped loot tables.</param>
/// <param name="Events">The mapped map events.</param>
/// <param name="VisualEffects">The mapped visual effects.</param>
/// <param name="Maps">The mapped map drafts.</param>
/// <param name="Rules">The mapped game rules.</param>
/// <param name="FallbackLocale">The localization fallback locale.</param>
/// <param name="Localization">The mapped localization set.</param>
/// <param name="TextCodepoints">The codepoints used by authored text.</param>
/// <param name="UiDocuments">The canonical UI documents.</param>
/// <param name="UiFiles">The client-only Gum interface project files.</param>
/// <param name="Assets">The asset requests in identity order.</param>
internal sealed record LoadedAuthoring(
    ImmutableArray<ClassDefinition> Classes,
    ImmutableArray<ItemDefinition> Items,
    ImmutableArray<NpcDefinition> Npcs,
    ImmutableArray<ShopDefinition> Shops,
    ImmutableArray<TilesetDefinition> Tilesets,
    ImmutableArray<DialogueDefinition> Dialogues,
    ImmutableArray<QuestDefinition> Quests,
    ImmutableArray<StatDefinition> Stats,
    ImmutableArray<VitalDefinition> Vitals,
    ImmutableArray<EquipmentSlotDefinition> EquipmentSlots,
    ImmutableArray<ItemCategoryDefinition> ItemCategories,
    ImmutableArray<DamageTypeDefinition> DamageTypes,
    ImmutableArray<RarityDefinition> Rarities,
    ImmutableArray<WeatherDefinition> Weathers,
    ImmutableArray<VariableDefinition> Variables,
    ImmutableArray<StatusDefinition> Statuses,
    ImmutableArray<SpellDefinition> Spells,
    ImmutableArray<LootTableDefinition> LootTables,
    ImmutableArray<EventDefinition> Events,
    ImmutableArray<VisualEffectDefinition> VisualEffects,
    ImmutableArray<MapMapper.MapDraft> Maps,
    GameRules Rules,
    string FallbackLocale,
    LocalizationSet Localization,
    ImmutableArray<int> TextCodepoints,
    ImmutableArray<UiDocumentLoader.UiDocument> UiDocuments,
    ImmutableArray<UiProjectLoader.UiFile> UiFiles,
    ImmutableArray<AssetRequest> Assets);

/// <summary>
/// Reads the authoring workspace into immutable content fragments.
/// </summary>
/// <remarks>
/// <para>
/// Files are enumerated per directory and sorted by ordinal path, so the mapping order — and therefore
/// every diagnostic that names an entry — is identical on every platform. Files are never identified by
/// path in content; the path only seeds diagnostics.
/// </para>
/// <para>
/// A missing optional document produces an empty section. A malformed document produces a structured
/// diagnostic and is skipped, so one bad file does not hide the rest of the workspace.
/// </para>
/// </remarks>
internal static class AuthoringLoader
{
    /// <summary>The authoring subdirectories of the workspace layout.</summary>
    internal const string DefinitionsDirectory = "definitions";

    /// <summary>The directory of map documents.</summary>
    internal const string MapsDirectory = "maps";

    /// <summary>The directory of locale documents.</summary>
    internal const string LocalizationDirectory = "localization";

    /// <summary>The directory of HUD documents.</summary>
    internal const string UiDirectory = "ui";

    /// <summary>The rules document file name.</summary>
    internal const string RulesFileName = "rules.json";

    /// <summary>Loads one authoring workspace.</summary>
    /// <param name="authoringRoot">The authoring root directory.</param>
    /// <param name="assetRoot">The asset root directory.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <param name="overlays">Folders whose definition and localization documents are loaded too.</param>
    /// <returns>The loaded workspace, or <see langword="null"/> when the root is unusable.</returns>
    internal static LoadedAuthoring? Load(
        string authoringRoot,
        string assetRoot,
        CompileDiagnosticBag diagnostics,
        EffectRegistry? effects = null,
        IReadOnlyList<string>? overlays = null)
    {
        ArgumentNullException.ThrowIfNull(authoringRoot);
        ArgumentNullException.ThrowIfNull(assetRoot);
        ArgumentNullException.ThrowIfNull(diagnostics);
        var registry = effects ?? EffectRegistry.BuiltIn;

        if (!Directory.Exists(authoringRoot))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MissingRoot,
                "The authoring root does not exist.",
                CompileSources.Document("."),
                "Point the request at the directory that holds rules.json and the authoring folders.");
            return null;
        }

        var rules = LoadRules(authoringRoot, diagnostics);
        var classes = new List<ClassDefinition>();
        var items = new List<ItemDefinition>();
        var npcs = new List<NpcDefinition>();
        var shops = new List<ShopDefinition>();
        var tilesets = new List<TilesetDefinition>();
        var dialogues = new List<DialogueDefinition>();
        var quests = new List<QuestDefinition>();
        var stats = new List<StatDefinition>();
        var vitals = new List<VitalDefinition>();
        var equipmentSlots = new List<EquipmentSlotDefinition>();
        var itemCategories = new List<ItemCategoryDefinition>();
        var damageTypes = new List<DamageTypeDefinition>();
        var rarities = new List<RarityDefinition>();
        var weathers = new List<WeatherDefinition>();
        var variables = new List<VariableDefinition>();
        var statuses = new List<StatusDefinition>();
        var spells = new List<SpellDefinition>();
        var lootTables = new List<LootTableDefinition>();
        var events = new List<EventDefinition>();
        var visualEffects = new List<VisualEffectDefinition>();

        string[] contentRoots = [authoringRoot, .. overlays ?? []];
        foreach (var root in contentRoots)
        {
            foreach (var file in AuthoringPaths.JsonFiles(root, DefinitionsDirectory, diagnostics))
            {
                var relative = AuthoringPaths.Relative(root, file);
                var document = AuthoringJson.Read(file, relative, AuthoringJsonContext.Default.DefinitionDocumentDto, diagnostics);
                if (document is null)
                {
                    continue;
                }

                var mapped = DefinitionMapper.Map(relative, document, diagnostics, registry);
                classes.AddRange(mapped.Classes);
                items.AddRange(mapped.Items);
                npcs.AddRange(mapped.Npcs);
                shops.AddRange(mapped.Shops);
                tilesets.AddRange(mapped.Tilesets);
                dialogues.AddRange(mapped.Dialogues);
                quests.AddRange(mapped.Quests);
                stats.AddRange(mapped.Stats);
                vitals.AddRange(mapped.Vitals);
                equipmentSlots.AddRange(mapped.EquipmentSlots);
                itemCategories.AddRange(mapped.ItemCategories);
                damageTypes.AddRange(mapped.DamageTypes);
                rarities.AddRange(mapped.Rarities);
                weathers.AddRange(mapped.Weathers);
                variables.AddRange(mapped.Variables);
                statuses.AddRange(mapped.Statuses);
                spells.AddRange(mapped.Spells);
                lootTables.AddRange(mapped.LootTables);
                events.AddRange(mapped.Events);
                visualEffects.AddRange(mapped.VisualEffects);
            }
        }

        var maps = new List<MapMapper.MapDraft>();
        foreach (var file in AuthoringPaths.JsonFiles(authoringRoot, MapsDirectory, diagnostics))
        {
            var relative = AuthoringPaths.Relative(authoringRoot, file);
            var document = AuthoringJson.Read(file, relative, AuthoringJsonContext.Default.MapDocumentDto, diagnostics);
            if (document is null)
            {
                continue;
            }

            var mapped = MapMapper.Map(relative, document, diagnostics);
            if (mapped is not null)
            {
                maps.Add(mapped);
            }
        }

        var localization = LoadLocalization(
            contentRoots,
            rules.FallbackLocale,
            diagnostics,
            out var textCodepoints);

        var uiDocuments = new List<UiDocumentLoader.UiDocument>();
        var uiIds = new HashSet<Guid>();
        foreach (var file in AuthoringPaths.JsonFiles(authoringRoot, UiDirectory, diagnostics))
        {
            var relative = AuthoringPaths.Relative(authoringRoot, file);
            var document = UiDocumentLoader.Load(
                authoringRoot,
                file,
                relative,
                textCodepoints,
                diagnostics);
            if (document is not { } loaded)
            {
                continue;
            }

            if (!uiIds.Add(loaded.Id))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateId,
                    FormattableString.Invariant($"The UI document identity '{loaded.Id:D}' is used twice."),
                    CompileSources.Document(relative),
                    "Give every UI document a unique identity.");
                continue;
            }

            uiDocuments.Add(loaded);
        }

        uiDocuments.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        var uiFiles = UiProjectLoader.Load(authoringRoot, diagnostics);

        var orderedCodepoints = new int[textCodepoints.Count];
        textCodepoints.CopyTo(orderedCodepoints);
        Array.Sort(orderedCodepoints);

        return new LoadedAuthoring(
            [.. classes],
            [.. items],
            [.. npcs],
            [.. shops],
            [.. tilesets],
            [.. dialogues],
            [.. quests],
            [.. stats],
            [.. vitals],
            [.. equipmentSlots],
            [.. itemCategories],
            [.. damageTypes],
            [.. rarities],
            [.. weathers],
            [.. variables],
            [.. statuses],
            [.. spells],
            [.. lootTables],
            [.. events],
            [.. visualEffects],
            [.. maps],
            rules.Rules,
            rules.FallbackLocale,
            localization,
            ImmutableArray.Create(orderedCodepoints),
            [.. uiDocuments],
            uiFiles,
            AssetManifestLoader.Load(authoringRoot, assetRoot, diagnostics));
    }

    /// <summary>Reads and maps the rules document.</summary>
    private static RulesMapper.MappedRules LoadRules(
        string authoringRoot,
        CompileDiagnosticBag diagnostics)
    {
        var path = Path.Combine(authoringRoot, RulesFileName);
        if (!File.Exists(path))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.MissingFile,
                "The authoring root has no rules.json document.",
                CompileSources.Document(RulesFileName),
                "Add rules.json with the movement, combat, vitals, progression, loot, and shop tunables.");
            return new RulesMapper.MappedRules(GameRules.Default, "en");
        }

        var document = AuthoringJson.Read(
            path,
            RulesFileName,
            AuthoringJsonContext.Default.RulesDocumentDto,
            diagnostics);
        return document is null
            ? new RulesMapper.MappedRules(GameRules.Default, "en")
            : RulesMapper.Map(RulesFileName, document, diagnostics);
    }

    /// <summary>Reads every localization document and maps the set.</summary>
    private static LocalizationSet LoadLocalization(
        string[] roots,
        string fallbackLocale,
        CompileDiagnosticBag diagnostics,
        out HashSet<int> textCodepoints)
    {
        var documents = new List<(string Path, LocalizationDocumentDto Document)>();
        foreach (var root in roots)
        {
            foreach (var file in AuthoringPaths.JsonFiles(root, LocalizationDirectory, diagnostics))
            {
                var relative = AuthoringPaths.Relative(root, file);
                var document = AuthoringJson.Read(
                    file,
                    relative,
                    AuthoringJsonContext.Default.LocalizationDocumentDto,
                    diagnostics);
                if (document is not null)
                {
                    documents.Add((relative, document));
                }
            }
        }

        var mapped = LocalizationMapper.Map(documents, fallbackLocale, diagnostics);
        textCodepoints = [];
        foreach (var codepoint in mapped.Codepoints)
        {
            textCodepoints.Add(codepoint);
        }

        return mapped.Set;
    }
}
