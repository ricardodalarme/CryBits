using System.Net;
using CryBits.Content.Format.Serialization;
using CryBits.Content.Workspace.Serialization;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using AssetsRpc = CryBits.Content.Service.Contracts.Assets;
using ProtoWorkspace = CryBits.Content.Service.Contracts.Workspace;
using ValidationRpc = CryBits.Content.Service.Contracts.Validation;

namespace CryBits.Content.Client;

/// <summary>
/// A typed gRPC client for the content tooling service.
/// </summary>
/// <remarks>
/// <para>
/// The client owns no server, game, protocol, or persistence type: it speaks only the
/// <c>content.v1</c> tooling protocol and the workspace edit vocabulary. It adds a bearer token,
/// bounded retry/backoff for transient unavailability, streaming upload/download, and revision watch.
/// </para>
/// <para>
/// Retries are limited to transient status codes and use a fixed exponential backoff without jitter so
/// CLI output and tests are deterministic. Mutating calls are only retried when the first response was
/// unavailable; a conflict or validation failure is never retried.
/// </para>
/// </remarks>
public sealed class ContentServiceClient : IDisposable
{
    private const int UploadChunkSize = 64 * 1024;

    private readonly GrpcChannel _channel;
    private readonly ContentClientOptions _options;
    private readonly Workspaces.WorkspacesClient _workspaces;
    private readonly AssetsRpc.AssetsClient _assets;
    private readonly Revisions.RevisionsClient _revisions;
    private readonly ValidationRpc.ValidationClient _validation;
    private bool _disposed;

    /// <summary>Creates a client over a gRPC endpoint.</summary>
    /// <param name="options">The client options.</param>
    /// <exception cref="ArgumentException"><see cref="ContentClientOptions.Address"/> is blank.</exception>
    public ContentServiceClient(ContentClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Address);

        _options = options;
        var handler = new SocketsHttpHandler
        {
            EnableMultipleHttp2Connections = true,
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
        };
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri(options.Address, UriKind.Absolute),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Timeout = Timeout.InfiniteTimeSpan,
        };

        _channel = GrpcChannel.ForAddress(
            options.Address,
            new GrpcChannelOptions
            {
                HttpClient = http,
                MaxReceiveMessageSize = checked((int)(ContentBundleFormat.MaxBundleLength + (1024 * 1024))),
                MaxSendMessageSize = checked((int)(ContentBundleFormat.MaxBundleLength + (1024 * 1024))),
            });

        _workspaces = new Workspaces.WorkspacesClient(_channel);
        _assets = new AssetsRpc.AssetsClient(_channel);
        _revisions = new Revisions.RevisionsClient(_channel);
        _validation = new ValidationRpc.ValidationClient(_channel);
    }

    /// <summary>Opens a draft against a base revision.</summary>
    /// <param name="baseRevision">The base revision, or <see cref="ContentRevision.Empty"/> for live.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The workspace.</returns>
    public Task<ProtoWorkspace> OpenWorkspaceAsync(ContentRevision baseRevision, CancellationToken ct = default) =>
        UnaryAsync(
            options => _workspaces.OpenAsync(
                new OpenWorkspaceRequest
                {
                    BaseRevision = baseRevision.IsEmpty ? string.Empty : baseRevision.Value.ToString("D"),
                },
                options),
            ct);

    /// <summary>Reads one workspace.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The workspace.</returns>
    public Task<ProtoWorkspace> GetWorkspaceAsync(Guid workspaceId, CancellationToken ct = default) =>
        UnaryAsync(
            options => _workspaces.GetAsync(new GetWorkspaceRequest { WorkspaceId = workspaceId.ToString("D") }, options),
            ct);

    /// <summary>Saves typed edits to a draft.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="baseRevision">The base revision the edits apply to.</param>
    /// <param name="edits">The edits to append.</param>
    /// <param name="assetHashes">The referenced asset hashes.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The updated workspace.</returns>
    public async Task<ProtoWorkspace> SaveDraftAsync(
        Guid workspaceId,
        ContentRevision baseRevision,
        IEnumerable<WorkspaceEdit> edits,
        IEnumerable<ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(assetHashes);

        var request = new SaveDraftRequest
        {
            WorkspaceId = workspaceId.ToString("D"),
            BaseRevision = baseRevision.Value.ToString("D"),
        };

        foreach (var edit in edits)
        {
            var (kind, payloadJson) = WorkspaceEditCodec.SerializeMessage(edit);
            request.Edits.Add(new WorkspaceEditMessage
            {
                Kind = kind,
                PayloadJson = payloadJson,
            });
        }

        foreach (var hash in assetHashes)
        {
            request.AssetHashes.Add(hash.ToHex());
        }

        var reply = await UnaryAsync(
            options => _workspaces.SaveDraftAsync(request, options),
            ct,
            retry: false).ConfigureAwait(false);
        return reply.Workspace;
    }

    /// <summary>Returns the document diff of a draft.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The diff.</returns>
    public Task<WorkspaceDiffReply> DiffAsync(Guid workspaceId, CancellationToken ct = default) =>
        UnaryAsync(
            options => _workspaces.DiffAsync(new WorkspaceRequest { WorkspaceId = workspaceId.ToString("D") }, options),
            ct);

    /// <summary>Validates a draft.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The validation report.</returns>
    public async Task<ValidationReport> ValidateDraftAsync(Guid workspaceId, CancellationToken ct = default)
    {
        var reply = await UnaryAsync(
            options => _validation.ValidateDraftAsync(
                new ValidateDraftRequest { WorkspaceId = workspaceId.ToString("D") },
                options),
            ct).ConfigureAwait(false);
        return reply.Report;
    }

    /// <summary>Returns whether an asset is stored.</summary>
    /// <param name="hash">The asset hash.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the asset exists.</returns>
    public async Task<bool> HasAssetAsync(ContentHash hash, CancellationToken ct = default)
    {
        var reply = await UnaryAsync(
            options => _assets.HasAsync(new HasAssetRequest { Hash = hash.ToHex() }, options),
            ct).ConfigureAwait(false);
        return reply.Exists;
    }

    /// <summary>Uploads an asset stream.</summary>
    /// <param name="hash">The content hash the bytes must match.</param>
    /// <param name="content">The asset stream.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The stored hash and length.</returns>
    public async Task<UploadAssetReply> UploadAssetAsync(
        ContentHash hash,
        Stream content,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        try
        {
            using var call = _assets.Upload(CallOptions(ct));
            await call.RequestStream.WriteAsync(
                new UploadAssetRequest
                {
                    Header = new UploadAssetHeader { Hash = hash.ToHex(), Length = content.CanSeek ? content.Length : 0 },
                }).ConfigureAwait(false);

            var buffer = new byte[UploadChunkSize];
            while (true)
            {
                var read = await content.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                await call.RequestStream.WriteAsync(
                    new UploadAssetRequest { Chunk = ByteString.CopyFrom(buffer, 0, read) }).ConfigureAwait(false);
            }

            await call.RequestStream.CompleteAsync().ConfigureAwait(false);
            return await call.ResponseAsync.ConfigureAwait(false);
        }
        catch (RpcException exception)
        {
            throw ContentClientException.From(exception);
        }
    }

    /// <summary>Downloads an asset into a stream.</summary>
    /// <param name="hash">The asset hash.</param>
    /// <param name="destination">The destination stream.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the asset is written.</returns>
    public async Task DownloadAssetAsync(
        ContentHash hash,
        Stream destination,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using var call = _assets.Download(
            new DownloadAssetRequest { Hash = hash.ToHex() },
            CallOptions(ct));
        try
        {
            await foreach (var chunk in call.ResponseStream.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await destination.WriteAsync(chunk.Data.Memory, ct).ConfigureAwait(false);
            }
        }
        catch (RpcException exception)
        {
            throw ContentClientException.From(exception);
        }
    }

    /// <summary>Lists revisions newest first.</summary>
    /// <param name="offset">The page offset.</param>
    /// <param name="limit">The page size.</param>
    /// <param name="status">The optional status filter.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The page.</returns>
    public Task<ListRevisionsReply> ListRevisionsAsync(
        int offset = 0,
        int limit = 50,
        RevisionStatus? status = null,
        CancellationToken ct = default) =>
        UnaryAsync(
            options => _revisions.ListAsync(
                new ListRevisionsRequest
                {
                    Page = new PageRequest { Offset = offset, Limit = limit },
                    Status = status ?? RevisionStatus.Unspecified,
                },
                options),
            ct);

    /// <summary>Reads one revision.</summary>
    /// <param name="revision">The revision.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The revision.</returns>
    public Task<RevisionMessage> GetRevisionAsync(ContentRevision revision, CancellationToken ct = default) =>
        UnaryAsync(
            options => _revisions.GetAsync(
                new GetRevisionRequest { Revision = revision.Value.ToString("D") },
                options),
            ct);

    /// <summary>Publishes a workspace draft.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="revision">The revision to allocate, or empty.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The validated revision.</returns>
    public async Task<RevisionMessage> PublishAsync(
        Guid workspaceId,
        ContentRevision revision,
        CancellationToken ct = default)
    {
        var reply = await UnaryAsync(
            options => _revisions.PublishAsync(
                new PublishRevisionRequest
                {
                    WorkspaceId = workspaceId.ToString("D"),
                    Revision = revision.IsEmpty ? string.Empty : revision.Value.ToString("D"),
                },
                options),
            ct,
            retry: false).ConfigureAwait(false);
        return reply.Revision;
    }

    /// <summary>Publishes a prebuilt bundle after service-side verification and validation.</summary>
    /// <param name="revision">The revision the bundle declares.</param>
    /// <param name="parentRevision">The validated revision the bundle was compiled from, or empty.</param>
    /// <param name="bundle">The bundle bytes.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The validated revision.</returns>
    public async Task<RevisionMessage> PublishBundleAsync(
        ContentRevision revision,
        ContentRevision parentRevision,
        ReadOnlyMemory<byte> bundle,
        CancellationToken ct = default)
    {
        var reply = await UnaryAsync(
            options => _revisions.PublishBundleAsync(
                new PublishBundleRequest
                {
                    Revision = revision.Value.ToString("D"),
                    ParentRevision = parentRevision.IsEmpty ? string.Empty : parentRevision.Value.ToString("D"),
                    Bundle = ByteString.CopyFrom(bundle.Span),
                },
                options),
            ct,
            retry: false).ConfigureAwait(false);
        return reply.Revision;
    }

    /// <summary>Promotes a validated revision to live.</summary>
    /// <param name="revision">The revision.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The promoted revision.</returns>
    public Task<RevisionMessage> PromoteAsync(ContentRevision revision, CancellationToken ct = default) =>
        UnaryAsync(
            options => _revisions.PromoteAsync(
                new PromoteRevisionRequest { Revision = revision.Value.ToString("D") },
                options),
            ct,
            retry: false);

    /// <summary>Rolls back to a previous revision.</summary>
    /// <param name="revision">The revision to make live.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The promoted revision.</returns>
    public Task<RevisionMessage> RollbackAsync(ContentRevision revision, CancellationToken ct = default) =>
        UnaryAsync(
            options => _revisions.RollbackAsync(
                new RollbackRevisionRequest { Revision = revision.Value.ToString("D") },
                options),
            ct,
            retry: false);

    /// <summary>Streams revision lifecycle events.</summary>
    /// <param name="afterRevision">The last revision the caller saw, or empty.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>An asynchronous sequence of changes.</returns>
    public async IAsyncEnumerable<RevisionChangeMessage> WatchRevisionsAsync(
        ContentRevision afterRevision,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        using var call = _revisions.Watch(
            new WatchRevisionsRequest
            {
                AfterRevision = afterRevision.IsEmpty ? string.Empty : afterRevision.Value.ToString("D"),
            },
            CallOptions(ct, deadline: null));
        await using var enumerator = call.ResponseStream.ReadAllAsync(ct).GetAsyncEnumerator(ct);
        while (true)
        {
            RevisionChangeMessage change;
            try
            {
                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    yield break;
                }

                change = enumerator.Current;
            }
            catch (RpcException exception)
            {
                throw ContentClientException.From(exception);
            }

            yield return change;
        }
    }

    /// <summary>Downloads a stored bundle.</summary>
    /// <param name="revision">The revision.</param>
    /// <param name="destination">The destination stream.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the bundle is written.</returns>
    public async Task DownloadBundleAsync(
        ContentRevision revision,
        Stream destination,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        using var call = _revisions.DownloadBundle(
            new GetRevisionRequest { Revision = revision.Value.ToString("D") },
            CallOptions(ct));
        try
        {
            await foreach (var chunk in call.ResponseStream.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await destination.WriteAsync(chunk.Data.Memory, ct).ConfigureAwait(false);
            }
        }
        catch (RpcException exception)
        {
            throw ContentClientException.From(exception);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _channel.Dispose();
    }

    private async Task<T> UnaryAsync<T>(
        Func<CallOptions, AsyncUnaryCall<T>> call,
        CancellationToken ct,
        bool retry = true)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                return await call(CallOptions(ct)).ResponseAsync.ConfigureAwait(false);
            }
            catch (RpcException exception) when (retry && IsTransient(exception.StatusCode) && attempt < _options.MaxRetries)
            {
                attempt++;
                var delay = TimeSpan.FromMilliseconds(
                    Math.Min(
                        _options.MaxBackoff.TotalMilliseconds,
                        _options.InitialBackoff.TotalMilliseconds * Math.Pow(2, attempt - 1)));
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (RpcException exception)
            {
                throw ContentClientException.From(exception);
            }
        }
    }

    private CallOptions CallOptions(CancellationToken ct, bool? deadline = true)
    {
        var headers = new Metadata();
        if (!string.IsNullOrWhiteSpace(_options.Token))
        {
            headers.Add(ContentAuthMetadata.AuthorizationKey, ContentAuthMetadata.Bearer(_options.Token));
        }

        DateTime? deadlineAt = deadline != false && _options.Deadline is { } configured
            ? DateTime.UtcNow + configured
            : null;

        return new CallOptions(
            headers,
            deadline: deadlineAt,
            cancellationToken: ct,
            writeOptions: new WriteOptions(WriteFlags.NoCompress));
    }

    private static bool IsTransient(StatusCode status) =>
        status is StatusCode.Unavailable or StatusCode.DeadlineExceeded;
}
