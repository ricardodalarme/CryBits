using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// The stable, typed key of one editable content document.
/// </summary>
/// <remarks>
/// <para>
/// A path identifies exactly one document: one definition (by kind and identity), one map metadata
/// document, one map chunk (map identity plus chunk coordinate), the game rules, one localization
/// entry (locale plus key), or one UI document. Two paths are equal only when their kind and the
/// identity inside that kind are equal, so a class identity and an item identity that share a UUID
/// never collide.
/// </para>
/// <para>
/// The value is an immutable, comparable struct, which makes it usable as a dictionary key and as the
/// canonical sort key of diffs and dirty-document reports. Ordering is the document kind, the
/// definition kind, the identity, the chunk coordinate, the locale, then the localization key.
/// </para>
/// <para>
/// <c>default</c> has <see cref="DocumentKind.None"/> and is not a valid path; the factories are the
/// only supported construction surface.
/// </para>
/// </remarks>
public readonly record struct DocumentPath : IComparable<DocumentPath>
{
    private DocumentPath(
        DocumentKind kind,
        DefinitionKind definitionKind,
        Guid id,
        ChunkCoord chunkCoord,
        bool hasChunkCoord,
        string locale,
        LocalizationKey key,
        string definitionName = "")
    {
        Kind = kind;
        DefinitionKind = definitionKind;
        Id = id;
        ChunkCoord = chunkCoord;
        HasChunkCoord = hasChunkCoord;
        Locale = locale;
        Key = key;
        DefinitionName = definitionName;
    }

    /// <summary>The kind of document this path addresses.</summary>
    public DocumentKind Kind { get; }

    /// <summary>
    /// The definition kind when <see cref="Kind"/> is <see cref="DocumentKind.Definition"/>; otherwise
    /// <see cref="DefinitionKind.None"/>.
    /// </summary>
    public DefinitionKind DefinitionKind { get; }

    /// <summary>
    /// The content name of a module definition, such as <c>mygame.ore</c>, when
    /// <see cref="DefinitionKind"/> is <see cref="DefinitionKind.Module"/>; otherwise the empty string.
    /// </summary>
    public string DefinitionName { get; }

    /// <summary>
    /// The stable identity of the document: a definition identity, a map identity, or a UI document
    /// identity. <see cref="Guid.Empty"/> for rules and localization paths.
    /// </summary>
    public Guid Id { get; }

    /// <summary>The chunk coordinate when <see cref="Kind"/> is <see cref="DocumentKind.MapChunk"/>.</summary>
    public ChunkCoord ChunkCoord { get; }

    /// <summary>Returns <see langword="true"/> when <see cref="ChunkCoord"/> is meaningful for this path.</summary>
    public bool HasChunkCoord { get; }

    /// <summary>The locale code when <see cref="Kind"/> is <see cref="DocumentKind.Localization"/>; otherwise the empty string.</summary>
    public string Locale { get; }

    /// <summary>The localization key when <see cref="Kind"/> is <see cref="DocumentKind.Localization"/>.</summary>
    public LocalizationKey Key { get; }

    /// <summary>Creates the path of one definition document.</summary>
    /// <typeparam name="T">The definition type of the identity.</typeparam>
    /// <param name="id">The definition identity.</param>
    /// <returns>The definition path.</returns>
    public static DocumentPath Definition<T>(ContentId<T> id)
        where T : Definition<T> =>
        ForDefinition(DefinitionKinds.Of<T>(), id.Value, DefinitionTypeNames.Of(typeof(T)));

    /// <summary>Creates the path of one map metadata document.</summary>
    /// <param name="id">The map identity.</param>
    /// <returns>The map path.</returns>
    public static DocumentPath Map(MapId id) =>
        new(DocumentKind.Map, DefinitionKind.None, id.Value, default, false, string.Empty, default);

    /// <summary>Creates the path of one map chunk document.</summary>
    /// <param name="map">The owning map identity.</param>
    /// <param name="coord">The chunk coordinate.</param>
    /// <returns>The chunk path.</returns>
    public static DocumentPath Chunk(MapId map, ChunkCoord coord) =>
        new(DocumentKind.MapChunk, DefinitionKind.None, map.Value, coord, true, string.Empty, default);

    /// <summary>Creates the path of the game rules document.</summary>
    /// <returns>The rules path.</returns>
    public static DocumentPath Rules() =>
        new(DocumentKind.Rules, DefinitionKind.None, Guid.Empty, default, false, string.Empty, default);

    /// <summary>Creates the path of one localization entry.</summary>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <returns>The localization path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="locale"/> is <see langword="null"/>.</exception>
    public static DocumentPath Localization(string locale, LocalizationKey key)
    {
        ArgumentNullException.ThrowIfNull(locale);

        return new(
            DocumentKind.Localization,
            DefinitionKind.None,
            Guid.Empty,
            default,
            false,
            locale,
            key);
    }

    /// <summary>Creates the path of one UI document.</summary>
    /// <param name="id">The UI document identity.</param>
    /// <returns>The UI document path.</returns>
    public static DocumentPath UiDocument(UiDocumentId id) =>
        new(DocumentKind.UiDocument, DefinitionKind.None, id.Value, default, false, string.Empty, default);

    /// <summary>The path of an asset's metadata.</summary>
    /// <param name="id">The asset identity.</param>
    public static DocumentPath Asset(AssetId id) =>
        new(DocumentKind.Asset, DefinitionKind.None, id.Value, default, false, string.Empty, default);

    /// <summary>Creates the path of one definition document a module adds.</summary>
    /// <param name="definitionType">The definition type.</param>
    /// <param name="id">The definition identity.</param>
    /// <returns>The module definition path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="definitionType"/> is <see langword="null"/>.</exception>
    public static DocumentPath ModuleDefinition(Type definitionType, Guid id)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        return ForDefinition(DefinitionKind.Module, id, DefinitionTypeNames.Of(definitionType));
    }

    /// <summary>Creates a definition path from its runtime discriminator.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <param name="definitionName">The content name when the kind is <see cref="DefinitionKind.Module"/>.</param>
    /// <returns>The definition path.</returns>
    internal static DocumentPath ForDefinition(DefinitionKind kind, Guid id, string definitionName = "") =>
        new(
            DocumentKind.Definition,
            kind,
            id,
            default,
            false,
            string.Empty,
            default,
            kind == DefinitionKind.Module ? definitionName : string.Empty);

    /// <inheritdoc />
    public int CompareTo(DocumentPath other)
    {
        var result = Kind.CompareTo(other.Kind);
        if (result != 0)
        {
            return result;
        }

        result = DefinitionKind.CompareTo(other.DefinitionKind);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(DefinitionName, other.DefinitionName);
        if (result != 0)
        {
            return result;
        }

        result = Id.CompareTo(other.Id);
        if (result != 0)
        {
            return result;
        }

        result = ChunkCoord.X.CompareTo(other.ChunkCoord.X);
        if (result != 0)
        {
            return result;
        }

        result = ChunkCoord.Y.CompareTo(other.ChunkCoord.Y);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(Locale, other.Locale);
        return result != 0 ? result : Key.CompareTo(other.Key);
    }

    /// <summary>Formats the path as stable invariant text.</summary>
    /// <returns>A path such as <c>map/{id}/chunk/0,0</c>.</returns>
    public override string ToString() =>
        Kind switch
        {
            DocumentKind.Definition when DefinitionKind == DefinitionKind.Module => FormattableString.Invariant(
                $"{DefinitionName}/{Id:D}"),
            DocumentKind.Definition => FormattableString.Invariant(
                $"{KindName(DefinitionKind)}/{Id:D}"),
            DocumentKind.Map => FormattableString.Invariant($"map/{Id:D}"),
            DocumentKind.MapChunk => FormattableString.Invariant(
                $"map/{Id:D}/chunk/{ChunkCoord.X},{ChunkCoord.Y}"),
            DocumentKind.Rules => "rules",
            DocumentKind.Localization => FormattableString.Invariant(
                $"localization/{Locale}/{Key.Value}"),
            DocumentKind.UiDocument => FormattableString.Invariant($"ui/{Id:D}"),
            DocumentKind.Asset => FormattableString.Invariant($"asset/{Id:D}"),
            _ => "none",
        };

    private static string KindName(DefinitionKind kind) =>
        kind switch
        {
            DefinitionKind.Class => "class",
            DefinitionKind.Item => "item",
            DefinitionKind.Npc => "npc",
            DefinitionKind.Shop => "shop",
            DefinitionKind.Tileset => "tileset",
            DefinitionKind.Dialogue => "dialogue",
            DefinitionKind.Quest => "quest",
            DefinitionKind.Stat => "stat",
            DefinitionKind.Vital => "vital",
            DefinitionKind.EquipmentSlot => "slot",
            DefinitionKind.ItemCategory => "category",
            DefinitionKind.DamageType => "damageType",
            DefinitionKind.Rarity => "rarity",
            DefinitionKind.Weather => "weather",
            DefinitionKind.Variable => "variable",
            DefinitionKind.Status => "status",
            DefinitionKind.Spell => "spell",
            DefinitionKind.LootTable => "loot-table",
            DefinitionKind.Event => "event",
            DefinitionKind.VisualEffect => "visual-effect",
            _ => "definition",
        };
}
