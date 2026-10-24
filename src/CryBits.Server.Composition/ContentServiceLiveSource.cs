using System.Runtime.CompilerServices;
using CryBits.Content.Client;
using CryBits.Content.Service.Contracts;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Server.Content;

namespace CryBits.Server.Composition;

/// <summary>
/// Adapts the content-service gRPC client to the server's <see cref="ILiveContentSource"/> port.
/// </summary>
/// <remarks>
/// <para>
/// The adapter is the only place the server layers touch <c>CryBits.Content.Client</c>. It maps the
/// tooling protocol to the three operations the agent needs — read the live revision, download its
/// bundle, watch live changes — and nothing else.
/// </para>
/// <para>
/// The gRPC channel is created on first use, so composing a server without a configured content service
/// never opens one. The bearer token and the endpoint never appear in a log or an exception message
/// produced here.
/// </para>
/// </remarks>
public sealed class ContentServiceLiveSource : ILiveContentSource, IDisposable
{
    private const string PromotedChange = "promoted";
    private const string RolledBackChange = "rolled_back";

    private readonly ContentAgentOptions _options;
    private readonly Lock _gate = new();
    private ContentServiceClient? _client;
    private bool _disposed;

    /// <summary>Creates the adapter.</summary>
    /// <param name="options">The content agent options carrying the endpoint and token.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ContentServiceLiveSource(ContentAgentOptions options) =>
        _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <inheritdoc />
    public async Task<LiveContentDescriptor> GetLiveAsync(CancellationToken cancellationToken = default)
    {
        var page = await Client.ListRevisionsAsync(
            offset: 0,
            limit: 1,
            status: RevisionStatus.Live,
            cancellationToken).ConfigureAwait(false);

        foreach (var revision in page.Revisions)
        {
            if (revision.Status != RevisionStatus.Live)
            {
                continue;
            }

            return DescribeLiveRevision(revision);
        }

        return LiveContentDescriptor.Empty;
    }

    /// <inheritdoc />
    public async Task<ReadOnlyMemory<byte>> DownloadBundleAsync(
        LiveContentDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await Client.DownloadBundleAsync(descriptor.Revision, buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>Maps one revision reply to the descriptor the agent may activate.</summary>
    /// <param name="revision">The revision reply from the content service.</param>
    /// <returns>The live descriptor.</returns>
    /// <exception cref="InvalidOperationException">
    /// The reply carries no usable revision identity or no verifiable bundle digest. A live revision the
    /// server cannot verify is a service failure, never an empty digest the agent might accept.
    /// </exception>
    public static LiveContentDescriptor DescribeLiveRevision(RevisionMessage revision)
    {
        ArgumentNullException.ThrowIfNull(revision);

        if (!TryParseRevision(revision.Revision, out var value))
        {
            throw new InvalidOperationException(
                "The live revision does not carry a usable revision identity.");
        }

        if (!TryParseHash(revision.BundleHash, out var hash))
        {
            // Reporting an empty digest would make the agent retry a bundle it can never accept as a
            // misleading hash mismatch, so the failure is surfaced as a service problem instead.
            throw new InvalidOperationException(
                "The live revision does not carry a verifiable bundle digest.");
        }

        return new LiveContentDescriptor(value, hash);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<LiveContentChange> WatchAsync(
        ContentRevision afterRevision,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var change in Client.WatchRevisionsAsync(afterRevision, cancellationToken)
            .ConfigureAwait(false))
        {
            var revision = TryParseRevision(change.Revision, out var value) ? value : ContentRevision.Empty;
            var affectsLive = string.Equals(change.Change, PromotedChange, StringComparison.Ordinal)
                || string.Equals(change.Change, RolledBackChange, StringComparison.Ordinal);
            yield return new LiveContentChange(revision, affectsLive);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ContentServiceClient? client;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            client = _client;
            _client = null;
        }

        client?.Dispose();
    }

    private ContentServiceClient Client
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _client ??= new ContentServiceClient(
                    new ContentClientOptions
                    {
                        Address = _options.Endpoint,
                        Token = string.IsNullOrWhiteSpace(_options.Token) ? null : _options.Token,

                        // Retry and backoff belong to the agent, which owns the live revision policy.
                        MaxRetries = 0,
                    });
            }
        }
    }

    private static bool TryParseRevision(string? text, out ContentRevision revision)
    {
        if (Guid.TryParseExact(text, "D", out var value) && value != Guid.Empty)
        {
            revision = new ContentRevision(value);
            return true;
        }

        revision = ContentRevision.Empty;
        return false;
    }

    private static bool TryParseHash(string? text, out ContentHash hash)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            hash = ContentHash.Empty;
            return false;
        }

        try
        {
            hash = ContentHash.Parse(text);
            return true;
        }
        catch (FormatException)
        {
            hash = ContentHash.Empty;
            return false;
        }
    }
}
