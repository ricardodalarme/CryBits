using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Hosting;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Store;
using CryBits.Core.Hashing;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using AssetsRpc = CryBits.Content.Service.Contracts.Assets;

namespace CryBits.Content.Service.Grpc;

/// <summary>Implements the streaming source-asset protocol.</summary>
/// <remarks>
/// Uploads are bounded by <see cref="ContentServiceOptions.MaxAssetBytes"/> and verified against the
/// SHA-256 the client claims. A mismatch never enters the content-addressed store. Downloads are served
/// in fixed chunks so a large asset never materializes on the wire as one message.
/// </remarks>
public sealed class AssetsGrpcService : AssetsRpc.AssetsBase
{
    private const int DownloadChunkSize = 64 * 1024;

    private readonly IContentAssetStore _assets;
    private readonly IDbContextFactory<ContentServiceDbContext> _contexts;
    private readonly ContentServiceOptions _options;
    private readonly TimeProvider _time;

    /// <summary>Creates the asset service.</summary>
    /// <param name="assets">The content-addressed asset store.</param>
    /// <param name="contexts">The content database context factory.</param>
    /// <param name="options">The host options.</param>
    /// <param name="time">The clock.</param>
    public AssetsGrpcService(
        IContentAssetStore assets,
        IDbContextFactory<ContentServiceDbContext> contexts,
        ContentServiceOptions options,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);

        _assets = assets;
        _contexts = contexts;
        _options = options;
        _time = time;
    }

    /// <inheritdoc />
    public override async Task<HasAssetReply> Has(HasAssetRequest request, ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Checking an asset requires the content editor role.");
        var hash = ParseHash(request.Hash);
        return new HasAssetReply { Exists = await _assets.ExistsAsync(hash, context.CancellationToken).ConfigureAwait(false) };
    }

    /// <inheritdoc />
    public override async Task<UploadAssetReply> Upload(
        IAsyncStreamReader<UploadAssetRequest> requestStream,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Uploading an asset requires the content editor role.");

        if (!await requestStream.MoveNext(context.CancellationToken).ConfigureAwait(false))
        {
            throw ContentGrpcErrors.Create(ContentServiceErrorCodes.InvalidArgument, "The upload stream is empty.");
        }

        var first = requestStream.Current;
        if (first.PartCase != UploadAssetRequest.PartOneofCase.Header)
        {
            throw ContentGrpcErrors.Create(ContentServiceErrorCodes.InvalidArgument, "The upload stream must start with a header.");
        }

        var hash = ParseHash(first.Header.Hash);
        if (first.Header.Length > _options.MaxAssetBytes)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                FormattableString.Invariant($"The asset exceeds the {_options.MaxAssetBytes}-byte upload limit."));
        }

        using var buffer = new MemoryStream(
            first.Header.Length is > 0 and <= int.MaxValue ? (int)first.Header.Length : 0);
        while (await requestStream.MoveNext(context.CancellationToken).ConfigureAwait(false))
        {
            var chunk = requestStream.Current;
            if (chunk.PartCase != UploadAssetRequest.PartOneofCase.Chunk)
            {
                throw ContentGrpcErrors.Create(
                    ContentServiceErrorCodes.InvalidArgument,
                    "Only header-then-chunk upload messages are accepted.");
            }

            if (buffer.Length + chunk.Chunk.Length > _options.MaxAssetBytes)
            {
                throw ContentGrpcErrors.Create(
                    ContentServiceErrorCodes.InvalidArgument,
                    FormattableString.Invariant($"The asset exceeds the {_options.MaxAssetBytes}-byte upload limit."));
            }

            await buffer.WriteAsync(chunk.Chunk.Memory, context.CancellationToken).ConfigureAwait(false);
        }

        var bytes = buffer.ToArray();
        var actual = ContentHash.From(bytes);
        if (actual != hash)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.HashMismatch,
                FormattableString.Invariant($"The uploaded bytes hash to '{actual.ToHex()}', not '{hash.ToHex()}'."));
        }

        var stored = await _assets.PutAsync(hash, bytes, context.CancellationToken).ConfigureAwait(false);
        if (stored.IsFailure)
        {
            throw ContentGrpcErrors.From(stored.Error);
        }

        await using var db = await _contexts.CreateDbContextAsync(context.CancellationToken).ConfigureAwait(false);
        var existing = await db.Assets
            .SingleOrDefaultAsync(asset => asset.Hash == hash.ToHex(), context.CancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            db.Assets.Add(new AssetEntity
            {
                Hash = hash.ToHex(),
                Length = bytes.Length,
                UploadedAt = _time.GetUtcNow(),
            });
            await db.SaveChangesAsync(context.CancellationToken).ConfigureAwait(false);
        }

        return new UploadAssetReply { Hash = hash.ToHex(), Length = bytes.Length };
    }

    /// <inheritdoc />
    public override async Task Download(
        DownloadAssetRequest request,
        IServerStreamWriter<AssetChunk> responseStream,
        ServerCallContext context)
    {
        ContentCaller.Require(context, static caller => caller.CanEdit, "Downloading an asset requires the content editor role.");
        var hash = ParseHash(request.Hash);
        var result = await _assets.GetAsync(hash, context.CancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            throw ContentGrpcErrors.From(result.Error);
        }

        var bytes = result.Value;
        var offset = 0;
        while (offset < bytes.Length)
        {
            var length = Math.Min(DownloadChunkSize, bytes.Length - offset);
            await responseStream.WriteAsync(
                new AssetChunk { Data = ByteString.CopyFrom(bytes.Span.Slice(offset, length)) },
                context.CancellationToken).ConfigureAwait(false);
            offset += length;
        }
    }

    private static ContentHash ParseHash(string value)
    {
        try
        {
            return ContentHash.Parse(value);
        }
        catch (FormatException)
        {
            throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.InvalidArgument,
                FormattableString.Invariant($"'{value}' is not a SHA-256 content hash."));
        }
    }
}
