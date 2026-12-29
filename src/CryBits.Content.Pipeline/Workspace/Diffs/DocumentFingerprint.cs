using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Hashing;

namespace CryBits.Content.Pipeline.Workspace.Diffs;

/// <summary>
/// Computes the stable document hashes used by diffs and three-way merges.
/// </summary>
/// <remarks>
/// <para>
/// The fingerprint is a canonical text projection of a document value hashed with SHA-256. It is not a
/// serialization format and is never parsed: it only has to be stable. Object properties are visited
/// in ordinal name order, collections in their own order, and dictionaries in ordinal key order, so two
/// structurally equal values always produce the same hash regardless of instance or insertion order.
/// </para>
/// <para>
/// Chunks are the exception: a chunk is identified by its own canonical <see cref="MapChunk.Hash"/>,
/// which the compiler also uses. A map document is hashed without its chunk manifest because the
/// manifest is derived from the chunk payloads; a chunk change is reported as a chunk change, not as a
/// map metadata change.
/// </para>
/// </remarks>
internal static class DocumentFingerprint
{
    private const int MaxDepth = 32;

    /// <summary>Computes the hash of one document.</summary>
    /// <param name="path">The document path, which selects the kind-specific hash.</param>
    /// <param name="value">The document value, or <see langword="null"/> when absent.</param>
    /// <returns>The document hash, or <see langword="null"/> when the document is absent.</returns>
    internal static ContentHash? Hash(DocumentPath path, object? value)
    {
        if (value is null)
        {
            return null;
        }

        return path.Kind switch
        {
            DocumentKind.MapChunk => ((MapChunk)value).Hash,
            DocumentKind.Map => Of(((MapDefinition)value) with { Chunks = ChunkIndex.Empty }),
            DocumentKind.Localization => Of((string)value),
            _ => Of(value),
        };
    }

    /// <summary>Determines whether two document values are the same document.</summary>
    /// <param name="path">The document path.</param>
    /// <param name="left">The first value, or <see langword="null"/> when absent.</param>
    /// <param name="right">The second value, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when both are absent or their hashes agree.</returns>
    internal static bool Same(DocumentPath path, object? left, object? right) =>
        ReferenceEquals(left, right) || Hash(path, left) == Hash(path, right);

    /// <summary>Computes the hash of an arbitrary document value.</summary>
    /// <param name="value">The value to project.</param>
    /// <returns>The canonical digest.</returns>
    internal static ContentHash Of(object value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var builder = new StringBuilder();
        Write(builder, value, depth: 0);
        return ContentHash.FromUtf8(builder.ToString());
    }

    private static void Write(StringBuilder builder, object? value, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidOperationException("A document value is nested too deeply to fingerprint.");
        }

        switch (value)
        {
            case null:
                builder.Append("null");
                return;
            case string text:
                builder
                    .Append("str:")
                    .Append(text.Length.ToString(CultureInfo.InvariantCulture))
                    .Append(':')
                    .Append(text);
                return;
            case ContentHash hash:
                builder.Append("hash:").Append(hash.ToHex());
                return;
            case Guid guid:
                builder.Append("guid:").Append(guid.ToString("D", CultureInfo.InvariantCulture));
                return;
            case char character:
                builder.Append("char:").Append(((int)character).ToString(CultureInfo.InvariantCulture));
                return;
            case bool flag:
                builder.Append(flag ? "bool:true" : "bool:false");
                return;
            case byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal:
                builder.Append("num:").Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            case Enum enumeration:
                builder
                    .Append("enum:")
                    .Append(ContentFingerprint.Name(enumeration.GetType()))
                    .Append(':')
                    .Append(
                        Convert
                            .ToInt64(enumeration, CultureInfo.InvariantCulture)
                            .ToString(CultureInfo.InvariantCulture)
                    );
                return;
            case IDictionary dictionary:
                WriteDictionary(builder, dictionary, depth);
                return;
            case IEnumerable sequence:
                WriteSequence(builder, sequence, depth);
                return;
            default:
                WriteObject(builder, value, depth);
                return;
        }
    }

    private static void WriteDictionary(StringBuilder builder, IDictionary dictionary, int depth)
    {
        var entries = new List<KeyValuePair<string, object?>>(dictionary.Count);
        foreach (DictionaryEntry entry in dictionary)
        {
            var key = new StringBuilder();
            Write(key, entry.Key, depth + 1);
            entries.Add(new KeyValuePair<string, object?>(key.ToString(), entry.Value));
        }

        entries.Sort(static (left, right) => string.CompareOrdinal(left.Key, right.Key));

        builder.Append("map{");
        foreach (var entry in entries)
        {
            builder.Append(entry.Key).Append('=');
            Write(builder, entry.Value, depth + 1);
            builder.Append(';');
        }

        builder.Append('}');
    }

    private static void WriteSequence(StringBuilder builder, IEnumerable sequence, int depth)
    {
        builder.Append('[');
        foreach (var item in sequence)
        {
            Write(builder, item, depth + 1);
            builder.Append(',');
        }

        builder.Append(']');
    }

    private static void WriteObject(StringBuilder builder, object value, int depth)
    {
        builder.Append("obj:").Append(ContentFingerprint.Name(value.GetType())).Append('{');

        var properties = value
            .GetType()
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(static property =>
                property.GetIndexParameters().Length == 0
                && property.GetMethod is { IsStatic: false }
                && !property.PropertyType.IsByRefLike
                && !property.PropertyType.IsByRef
                && !(
                    property.SetMethod is null
                    && Attribute.IsDefined(property, typeof(JsonIgnoreAttribute), inherit: true)
                )
            )
            .OrderBy(static property => property.Name, StringComparer.Ordinal)
            .ToArray();

        foreach (var property in properties)
        {
            builder.Append(property.Name).Append('=');
            Write(builder, property.GetValue(value), depth + 1);
            builder.Append(';');
        }

        builder.Append('}');
    }
}
