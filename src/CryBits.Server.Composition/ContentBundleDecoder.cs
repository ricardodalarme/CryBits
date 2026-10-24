using CryBits.Content.Format.Reading;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Server.Content;

namespace CryBits.Server.Composition;

/// <summary>
/// Decodes a downloaded content bundle with the runtime bundle reader.
/// </summary>
/// <remarks>
/// The adapter lives in the composition root because the runtime bundle reader belongs to
/// <c>CryBits.Content.Format</c>, which the server layer does not reference (ADR-052). Composition
/// references it directly, so the edge is guarded by the architecture rules instead of being satisfied
/// transitively. The agent only sees the narrow <see cref="IContentBundleDecoder"/> port, so a decode
/// failure stays a structured result and never unwinds the agent.
/// </remarks>
public sealed class ContentBundleDecoder : IContentBundleDecoder
{
    /// <inheritdoc />
    public ContentSnapshotDecodeResult Decode(
        ReadOnlyMemory<byte> bundle,
        ContentHash expectedSchemaHash,
        ContentRevision expectedRevision)
    {
        var decoded = ContentBundleSnapshotReader.Read(bundle.Span, expectedSchemaHash, expectedRevision);
        if (!decoded.Success || decoded.Snapshot is null)
        {
            var error = decoded.Error!.Value;
            var location = error.Section is { } section ? $" in {section}" : string.Empty;
            return ContentSnapshotDecodeResult.Fail(
                error.Code.ToString(),
                FormattableString.Invariant($"{error.Message}{location}"));
        }

        return ContentSnapshotDecodeResult.Ok(decoded.Snapshot);
    }
}
