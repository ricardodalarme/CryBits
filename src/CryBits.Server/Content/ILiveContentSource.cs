using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Server.Content;

/// <summary>
/// A live revision descriptor the server may activate.
/// </summary>
/// <param name="Revision">The live content revision.</param>
/// <param name="BundleHash">The SHA-256 identity the service recorded for the stored bundle.</param>
/// <remarks>
/// The descriptor is the verification contract between the source and the agent: the downloaded bytes
/// must hash to <see cref="BundleHash"/> before anything is decoded, so a truncated or substituted
/// download cannot be activated. Use <see cref="Empty"/> when nothing is live.
/// </remarks>
public readonly record struct LiveContentDescriptor(ContentRevision Revision, ContentHash BundleHash)
{
    /// <summary>The descriptor for "nothing is live".</summary>
    public static LiveContentDescriptor Empty => default;

    /// <summary>Whether no revision is live.</summary>
    public bool IsEmpty => Revision.IsEmpty;
}

/// <summary>
/// One revision lifecycle event reported by the content service.
/// </summary>
/// <param name="Revision">The revision the event refers to.</param>
/// <param name="AffectsLive">
/// Whether the event changes what is live. A promotion or rollback does; a publication of a validated
/// revision does not, and the agent ignores it.
/// </param>
public readonly record struct LiveContentChange(ContentRevision Revision, bool AffectsLive);

/// <summary>
/// The narrow port the content agent uses to reach the content service.
/// </summary>
/// <remarks>
/// <para>
/// The port exists so the agent owns no transport type: the composition root adapts
/// <c>CryBits.Content.Client.ContentServiceClient</c> to it, and tests substitute a fake source to drive
/// activation, failure, retry, and watch filtering deterministically.
/// </para>
/// <para>
/// Implementations may perform network I/O. The agent only calls them from its own background worker,
/// never from the tick thread and never from a transport callback.
/// </para>
/// </remarks>
public interface ILiveContentSource
{
    /// <summary>Reads the revision currently live.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The live descriptor, or <see cref="LiveContentDescriptor.Empty"/> when nothing is live.</returns>
    Task<LiveContentDescriptor> GetLiveAsync(CancellationToken cancellationToken = default);

    /// <summary>Downloads the complete bundle for one live descriptor.</summary>
    /// <param name="descriptor">The revision to download.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>The bundle bytes, exactly as the service stored them.</returns>
    Task<ReadOnlyMemory<byte>> DownloadBundleAsync(
        LiveContentDescriptor descriptor,
        CancellationToken cancellationToken = default);

    /// <summary>Streams revision lifecycle events after a revision.</summary>
    /// <param name="afterRevision">The last revision the agent activated, or empty to start from live.</param>
    /// <param name="cancellationToken">Cancels the stream.</param>
    /// <returns>An asynchronous sequence of change events.</returns>
    IAsyncEnumerable<LiveContentChange> WatchAsync(
        ContentRevision afterRevision,
        CancellationToken cancellationToken = default);
}
