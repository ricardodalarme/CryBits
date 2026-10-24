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
            if (revision.Status != RevisionStatus.Live || !TryParseRevision(revision.Revision, out var value))
            {
                continue;
            }

            var hash = TryParseHash(revision.BundleHash);
            return new LiveContentDescriptor(value, hash);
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

    private static ContentHash TryParseHash(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ContentHash.Empty;
        }

        try
        {
            return ContentHash.Parse(text);
        }
        catch (FormatException)
        {
            return ContentHash.Empty;
        }
    }
}
