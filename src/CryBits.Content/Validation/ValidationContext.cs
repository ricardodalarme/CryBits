using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Validation;

/// <summary>
/// The read-only state one validation pass shares between its rule groups.
/// </summary>
/// <remarks>
/// The context never copies or mutates the snapshot. It only exposes the catalogs plus a diagnostic
/// bag and the reference lookups every rule group needs, so a rule reports a problem without
/// duplicating catalog access.
/// </remarks>
internal sealed class ValidationContext
{
    private readonly DiagnosticBag _bag = new();

    /// <summary>Creates a context over one snapshot.</summary>
    /// <param name="snapshot">The snapshot to validate.</param>
    /// <param name="effects">The effect registry recognized by this validation pass.</param>
    internal ValidationContext(ContentSnapshot snapshot, ContentVocabulary? effects = null)
    {
        Snapshot = snapshot;
        Effects = effects ?? ContentVocabulary.BuiltIn;
    }

    /// <summary>The snapshot under validation.</summary>
    internal ContentSnapshot Snapshot { get; }

    /// <summary>The definition catalogs of the snapshot.</summary>
    internal DefinitionSet Definitions => Snapshot.Definitions;

    /// <summary>The map catalog of the snapshot.</summary>
    internal MapCatalog Maps => Snapshot.Maps;

    /// <summary>The asset catalog of the snapshot.</summary>
    internal AssetCatalog Assets => Snapshot.Assets;

    /// <summary>The localization set of the snapshot.</summary>
    internal LocalizationSet Localization => Snapshot.Localization;

    /// <summary>The game rule tunables of the snapshot.</summary>
    internal GameRules Rules => Snapshot.Rules;

    /// <summary>The effect registry that decides which effect discriminators are known.</summary>
    internal ContentVocabulary Effects { get; }

    /// <summary>Adds a blocking diagnostic.</summary>
    /// <param name="code">The stable code.</param>
    /// <param name="message">The human-readable message.</param>
    /// <param name="source">The definition, map, chunk, or key the diagnostic belongs to.</param>
    internal void Error(string code, string message, string? source) =>
        _bag.Add(new Diagnostic(code, DiagnosticSeverity.Error, message, source));

    /// <summary>Adds a non-blocking diagnostic.</summary>
    /// <param name="code">The stable code.</param>
    /// <param name="message">The human-readable message.</param>
    /// <param name="source">The definition, map, chunk, or key the diagnostic belongs to.</param>
    internal void Warning(string code, string message, string? source) =>
        _bag.Add(new Diagnostic(code, DiagnosticSeverity.Warning, message, source));

    /// <summary>Returns <see langword="true"/> when the asset catalog holds the identity.</summary>
    /// <param name="id">The asset identity to resolve.</param>
    internal bool HasAsset(AssetId id) => !id.IsEmpty && Assets.TryGet(id, out _);

    /// <summary>Resolves a map by identity, treating the empty identity as absent.</summary>
    /// <param name="id">The map identity to resolve.</param>
    /// <param name="map">The matching map when found.</param>
    internal bool TryGetMap(MapId id, [NotNullWhen(true)] out MapContent? map)
    {
        if (id.IsEmpty || !Maps.TryGet(id, out var found))
        {
            map = null;
            return false;
        }

        map = found;
        return true;
    }

    /// <summary>Resolves a class definition, treating the empty identity as absent.</summary>
    /// <param name="id">The class identity to resolve.</param>
    /// <param name="definition">The matching definition when found.</param>
    internal bool TryGetClass(ContentId<ClassDefinition> id, [NotNullWhen(true)] out ClassDefinition? definition) =>
        TryGet(Definitions.Classes, id, out definition);

    /// <summary>Resolves an item definition, treating the empty identity as absent.</summary>
    /// <param name="id">The item identity to resolve.</param>
    /// <param name="definition">The matching definition when found.</param>
    internal bool TryGetItem(ContentId<ItemDefinition> id, [NotNullWhen(true)] out ItemDefinition? definition) =>
        TryGet(Definitions.Items, id, out definition);

    /// <summary>Resolves an NPC definition, treating the empty identity as absent.</summary>
    /// <param name="id">The NPC identity to resolve.</param>
    /// <param name="definition">The matching definition when found.</param>
    internal bool TryGetNpc(ContentId<NpcDefinition> id, [NotNullWhen(true)] out NpcDefinition? definition) =>
        TryGet(Definitions.Npcs, id, out definition);

    /// <summary>Resolves a shop definition, treating the empty identity as absent.</summary>
    /// <param name="id">The shop identity to resolve.</param>
    /// <param name="definition">The matching definition when found.</param>
    internal bool TryGetShop(ContentId<ShopDefinition> id, [NotNullWhen(true)] out ShopDefinition? definition) =>
        TryGet(Definitions.Shops, id, out definition);

    /// <summary>Resolves a tileset definition, treating the empty identity as absent.</summary>
    /// <param name="id">The tileset identity to resolve.</param>
    /// <param name="definition">The matching definition when found.</param>
    internal bool TryGetTileset(
        ContentId<TilesetDefinition> id,
        [NotNullWhen(true)] out TilesetDefinition? definition
    ) => TryGet(Definitions.Tilesets, id, out definition);

    /// <summary>Builds the ordered immutable report for this pass.</summary>
    internal ValidationReport ToReport() => new(_bag);

    private static bool TryGet<T>(DefinitionCatalog<T> catalog, ContentId<T> id, [NotNullWhen(true)] out T? definition)
        where T : Definition<T>
    {
        if (id.IsEmpty || !catalog.TryGet(id, out var found))
        {
            definition = null;
            return false;
        }

        definition = found;
        return true;
    }
}
