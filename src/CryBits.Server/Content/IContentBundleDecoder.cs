using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Server.Content;

/// <summary>
/// The outcome of decoding one downloaded content bundle.
/// </summary>
/// <param name="Success">Whether the bundle decoded into a usable snapshot.</param>
/// <param name="Snapshot">The decoded snapshot when <paramref name="Success"/> is <see langword="true"/>.</param>
/// <param name="ErrorCode">A stable failure code when the decode failed.</param>
/// <param name="ErrorDetail">A bounded human-readable failure description that never contains a secret.</param>
/// <remarks>
/// The decode port keeps the agent independent of the bundle format assembly. The composition root
/// implements it over the runtime bundle reader.
/// </remarks>
public readonly record struct ContentSnapshotDecodeResult(
    bool Success,
    ContentSnapshot? Snapshot,
    string? ErrorCode,
    string? ErrorDetail)
{
    /// <summary>Builds a successful decode result.</summary>
    /// <param name="snapshot">The decoded snapshot.</param>
    /// <returns>A successful result.</returns>
    public static ContentSnapshotDecodeResult Ok(ContentSnapshot snapshot) =>
        new(true, snapshot, null, null);

    /// <summary>Builds a failed decode result.</summary>
    /// <param name="code">The stable failure code.</param>
    /// <param name="detail">The failure description.</param>
    /// <returns>A failed result with no snapshot.</returns>
    public static ContentSnapshotDecodeResult Fail(string code, string detail) =>
        new(false, null, code, detail);
}

/// <summary>
/// Decodes a content bundle into the immutable runtime snapshot.
/// </summary>
/// <remarks>
/// The implementation never throws for malformed input and performs no I/O: the agent has already
/// downloaded and hash-verified the bytes.
/// </remarks>
public interface IContentBundleDecoder
{
    /// <summary>Decodes one bundle.</summary>
    /// <param name="bundle">The verified bundle bytes.</param>
    /// <param name="expectedSchemaHash">The schema identity this server supports.</param>
    /// <param name="expectedRevision">The revision the caller intends to activate.</param>
    /// <returns>The decoded snapshot, or a structured failure.</returns>
    ContentSnapshotDecodeResult Decode(
        ReadOnlyMemory<byte> bundle,
        ContentHash expectedSchemaHash,
        ContentRevision expectedRevision);
}
