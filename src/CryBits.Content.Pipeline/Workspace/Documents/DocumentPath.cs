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
        ContentType? type,
        Guid id,
        ChunkCoord chunkCoord,
        bool hasChunkCoord,
        string locale,
        LocalizationKey key)
    {
        Kind = kind;
        Type = type;
        Id = id;
        ChunkCoord = chunkCoord;
        HasChunkCoord = hasChunkCoord;
        Locale = locale;
        Key = key;
    }

    /// <summary>What the path addresses.</summary>
    public DocumentKind Kind { get; }

    /// <summary>The content type of a definition path, otherwise <see langword="null"/>.</summary>
    public ContentType? Type { get; }

    /// <summary>The identity of the document.</summary>
    public Guid Id { get; }

    /// <summary>The chunk of a chunk path.</summary>
    public ChunkCoord ChunkCoord { get; }

    /// <summary>Whether the path names a chunk.</summary>
    public bool HasChunkCoord { get; }

    /// <summary>The locale of a text path.</summary>
    public string Locale { get; }

    /// <summary>The key of a text path.</summary>
    public LocalizationKey Key { get; }

    /// <summary>The path of one definition.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    /// <param name="id">Its identity.</param>
    public static DocumentPath Definition<T>(ContentId<T> id)
        where T : Definition<T> =>
        Definition(ContentType.Of<T>(), id.Value);

    /// <summary>The path of one definition.</summary>
    /// <param name="type">The content type.</param>
    /// <param name="id">Its identity.</param>
    public static DocumentPath Definition(ContentType type, Guid id)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new(DocumentKind.Definition, type, id, default, false, string.Empty, default);
    }

    public static DocumentPath Map(MapId id) =>
        new(DocumentKind.Map, null, id.Value, default, false, string.Empty, default);

    /// <summary>Creates the path of one map chunk document.</summary>
    /// <param name="map">The owning map identity.</param>
    /// <param name="coord">The chunk coordinate.</param>
    /// <returns>The chunk path.</returns>
    public static DocumentPath Chunk(MapId map, ChunkCoord coord) =>
        new(DocumentKind.MapChunk, null, map.Value, coord, true, string.Empty, default);

    /// <summary>Creates the path of the game rules document.</summary>
    /// <returns>The rules path.</returns>
    public static DocumentPath Rules() =>
        new(DocumentKind.Rules, null, Guid.Empty, default, false, string.Empty, default);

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
            null,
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
        new(DocumentKind.UiDocument, null, id.Value, default, false, string.Empty, default);

    /// <summary>The path of an asset's metadata.</summary>
    /// <param name="id">The asset identity.</param>
    public static DocumentPath Asset(AssetId id) =>
        new(DocumentKind.Asset, null, id.Value, default, false, string.Empty, default);

    public int CompareTo(DocumentPath other)
    {
        var result = Kind.CompareTo(other.Kind);
        if (result != 0)
        {
            return result;
        }

        result = (Type?.Order ?? -1).CompareTo(other.Type?.Order ?? -1);
        if (result != 0)
        {
            return result;
        }

        result = string.CompareOrdinal(Type?.Name, other.Type?.Name);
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
            DocumentKind.Definition => FormattableString.Invariant($"{Type!.Name}/{Id:D}"),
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
}
