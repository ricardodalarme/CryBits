using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;

namespace CryBits.Content.Catalogs;

/// <summary>
/// One immutable view of the published content a simulation runs against.
/// </summary>
/// <remarks>
/// <para>
/// A snapshot groups the whole content surface — definitions, maps, assets, rules, and localization
/// — under a single <see cref="Revision"/> and <see cref="SchemaVersion"/>, so a tick, a client
/// handshake, and an editor preview can agree on exactly one consistent catalog set.
/// </para>
/// <para>
/// Every catalog is the immutable instance supplied to the constructor. The snapshot never copies,
/// mutates, reindexes, or lazily loads them; lookups therefore keep the O(1) cost of the underlying
/// catalog and two snapshots that differ only in identity can share the same catalog instances.
/// </para>
/// <para>
/// The snapshot performs no I/O and holds no mutable cache, so it can be shared across threads and
/// across ticks.
/// </para>
/// </remarks>
public sealed class ContentSnapshot
{
    /// <summary>
    /// An empty snapshot: no definitions, maps, assets, or localization, the current schema version,
    /// the empty revision, and <see cref="GameRules.Default"/>.
    /// </summary>
    /// <remarks>
    /// The empty snapshot is valid and usable for tests, editor placeholders, and before the first
    /// publish. It is not a substitute for validated content.
    /// </remarks>
    public static ContentSnapshot Empty { get; } = new(
        ContentRevision.Empty,
        ContentSchemaVersion.Current,
        DefinitionSet.Empty,
        MapCatalog.Empty,
        AssetCatalog.Empty,
        GameRules.Default,
        LocalizationSet.Empty);

    /// <summary>Creates a snapshot from its revision, schema version, and catalogs.</summary>
    /// <param name="revision">
    /// The published revision the catalogs belong to. <see cref="ContentRevision.Empty"/> is allowed
    /// only when the snapshot is empty; a snapshot that holds any definition, map, asset, or
    /// localization entry must carry a non-empty revision.
    /// </param>
    /// <param name="schemaVersion">The content model version. Must be positive.</param>
    /// <param name="definitions">The definition set.</param>
    /// <param name="maps">The map catalog.</param>
    /// <param name="assets">The asset catalog.</param>
    /// <param name="rules">The game rule tunables.</param>
    /// <param name="localization">The localization set.</param>
    /// <exception cref="ArgumentNullException">A catalog argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="schemaVersion"/> is not positive.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="revision"/> is empty while the snapshot holds content.
    /// </exception>
    public ContentSnapshot(
        ContentRevision revision,
        ContentSchemaVersion schemaVersion,
        DefinitionSet definitions,
        MapCatalog maps,
        AssetCatalog assets,
        GameRules rules,
        LocalizationSet localization)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schemaVersion.Value, nameof(schemaVersion));
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(localization);

        if (revision.IsEmpty && HasContent(definitions, maps, assets, localization))
        {
            throw new ArgumentException(
                "A non-empty content snapshot requires a non-empty content revision.",
                nameof(revision));
        }

        Revision = revision;
        SchemaVersion = schemaVersion;
        Definitions = definitions;
        Maps = maps;
        Assets = assets;
        Rules = rules;
        Localization = localization;
    }

    /// <summary>The published revision the catalogs belong to.</summary>
    public ContentRevision Revision { get; }

    /// <summary>The content model version of the catalogs.</summary>
    public ContentSchemaVersion SchemaVersion { get; }

    /// <summary>The definition set.</summary>
    public DefinitionSet Definitions { get; }

    /// <summary>The map catalog.</summary>
    public MapCatalog Maps { get; }

    /// <summary>The asset catalog.</summary>
    public AssetCatalog Assets { get; }

    /// <summary>The game rule tunables.</summary>
    public GameRules Rules { get; }

    /// <summary>The localization set.</summary>
    public LocalizationSet Localization { get; }

    /// <summary>Returns a snapshot with a different revision and every other value shared.</summary>
    /// <param name="revision">The revision the new snapshot reports.</param>
    /// <returns>
    /// A new snapshot whose catalogs, rules, and schema version are the same instances and values as
    /// this one.
    /// </returns>
    /// <remarks>
    /// Use this when only the identity of a publication changed, for example when a revision is
    /// re-issued for the same content. It never re-indexes or copies a catalog.
    /// </remarks>
    public ContentSnapshot WithRevision(ContentRevision revision) =>
        new(revision, SchemaVersion, Definitions, Maps, Assets, Rules, Localization);

    /// <summary>Returns a snapshot with different definitions and every other value shared.</summary>
    /// <param name="definitions">The definition set of the new snapshot.</param>
    public ContentSnapshot WithDefinitions(DefinitionSet definitions) =>
        new(Revision, SchemaVersion, definitions, Maps, Assets, Rules, Localization);

    /// <summary>Returns the same content with other assets.</summary>
    public ContentSnapshot WithAssets(AssetCatalog assets) =>
        new(Revision, SchemaVersion, Definitions, Maps, assets, Rules, Localization);

    private static bool HasContent(
        DefinitionSet definitions,
        MapCatalog maps,
        AssetCatalog assets,
        LocalizationSet localization) =>
        definitions.Classes.Count > 0 ||
        definitions.Items.Count > 0 ||
        definitions.Npcs.Count > 0 ||
        definitions.Shops.Count > 0 ||
        definitions.Tilesets.Count > 0 ||
        definitions.Stats.Count > 0 ||
        definitions.Vitals.Count > 0 ||
        definitions.EquipmentSlots.Count > 0 ||
        definitions.ItemCategories.Count > 0 ||
        definitions.DamageTypes.Count > 0 ||
        definitions.Rarities.Count > 0 ||
        definitions.Weathers.Count > 0 ||
        definitions.Variables.Count > 0 ||
        definitions.Statuses.Count > 0 ||
        definitions.Spells.Count > 0 ||
        definitions.LootTables.Count > 0 ||
        definitions.Events.Count > 0 ||
        definitions.VisualEffects.Count > 0 ||
        maps.Count > 0 ||
        assets.Count > 0 ||
        localization.Locales.Count > 0;
}
