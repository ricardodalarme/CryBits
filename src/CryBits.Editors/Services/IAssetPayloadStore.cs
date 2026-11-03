using CryBits.Core.Hashing;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editors.Services;

/// <summary>
/// The editor-owned store of binary asset payloads that are not yet stored by the content service.
/// </summary>
/// <remarks>
/// <para>
/// A content snapshot carries <see cref="CryBits.Content.Assets.AssetDescriptor"/> metadata only; the
/// bytes live on the content service. Imported bytes therefore need an editor-side home until the
/// publish step streams them to the service. This store is that home.
/// </para>
/// <para>
/// The store is content addressed: a payload is keyed by the <see cref="ContentHash"/> of its bytes, so
/// registering the same bytes twice is a no-op and a caller can never attach the wrong bytes to a
/// descriptor. It performs no I/O and never mutates a catalog; it is not an asset manifest.
/// </para>
/// </remarks>
public interface IAssetPayloadStore
{
    /// <summary>The content hashes of every stored payload.</summary>
    /// <remarks>
    /// The publish step uploads these in addition to the hashes the draft references, so an imported
    /// payload is on the service before any revision can name it.
    /// </remarks>
    IReadOnlyCollection<ContentHash> Hashes { get; }

    /// <summary>Registers a payload and returns its content hash.</summary>
    /// <param name="bytes">The payload bytes. They are copied.</param>
    /// <returns>The <see cref="ContentHash"/> of the payload.</returns>
    ContentHash Register(ReadOnlySpan<byte> bytes);

    /// <summary>Returns <see langword="true"/> when a payload with the hash is stored.</summary>
    /// <param name="hash">The content hash to test.</param>
    bool Contains(ContentHash hash);

    /// <summary>Opens a read-only stream over a stored payload.</summary>
    /// <param name="hash">The content hash of the payload.</param>
    /// <param name="content">The payload stream when it is stored.</param>
    /// <returns><see langword="true"/> when the payload is stored.</returns>
    bool TryOpen(ContentHash hash, [NotNullWhen(true)] out Stream? content);
}

/// <summary>
/// An in-memory, thread-safe, content-addressed asset payload store.
/// </summary>
/// <remarks>
/// The implementation copies every registered payload, serves each read from a fresh
/// <see cref="MemoryStream"/> that cannot mutate the stored bytes, and compares only by
/// <see cref="ContentHash"/>. Identical bytes registered twice share one entry.
/// </remarks>
public sealed class EditorAssetPayloadStore : IAssetPayloadStore
{
    private readonly ConcurrentDictionary<ContentHash, byte[]> _payloads = new();

    /// <summary>The number of stored payloads.</summary>
    public int Count => _payloads.Count;

    /// <inheritdoc />
    public IReadOnlyCollection<ContentHash> Hashes => _payloads.Keys.ToArray();

    /// <inheritdoc />
    public ContentHash Register(ReadOnlySpan<byte> bytes)
    {
        var hash = ContentHash.From(bytes);
        _payloads.TryAdd(hash, bytes.ToArray());
        return hash;
    }

    /// <inheritdoc />
    public bool Contains(ContentHash hash) => _payloads.ContainsKey(hash);

    /// <inheritdoc />
    public bool TryOpen(ContentHash hash, [NotNullWhen(true)] out Stream? content)
    {
        if (_payloads.TryGetValue(hash, out var bytes))
        {
            content = new MemoryStream(bytes, writable: false);
            return true;
        }

        content = null;
        return false;
    }
}
