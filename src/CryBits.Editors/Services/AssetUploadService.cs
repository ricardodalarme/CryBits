using CryBits.Core.Hashing;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editors.Services;

/// <summary>The disposition of one asset payload during the pre-publish upload step.</summary>
public enum AssetUploadState
{
    /// <summary>The service already stored the payload; nothing was uploaded.</summary>
    AlreadyStored = 0,

    /// <summary>The payload was streamed to the service and matched its content hash.</summary>
    Uploaded = 1,

    /// <summary>The editor holds no payload for the hash, so it cannot upload it.</summary>
    MissingPayload = 2,

    /// <summary>The bytes on the wire did not hash to the declared content hash.</summary>
    HashMismatch = 3,

    /// <summary>The content service rejected or failed the upload.</summary>
    Failed = 4,
}

/// <summary>One asset's upload disposition.</summary>
/// <param name="Hash">The asset content hash.</param>
/// <param name="State">The upload disposition.</param>
/// <param name="Message">A human-readable detail.</param>
public sealed record AssetUploadOutcome(ContentHash Hash, AssetUploadState State, string Message)
{
    /// <summary>Returns <see langword="true"/> when the payload is available to the service.</summary>
    public bool Succeeded => State is AssetUploadState.Uploaded or AssetUploadState.AlreadyStored;
}

/// <summary>The result of the pre-publish upload step.</summary>
/// <param name="Assets">One outcome per referenced asset, in content-hash order.</param>
public sealed record AssetUploadReport(ImmutableArray<AssetUploadOutcome> Assets)
{
    /// <summary>An empty report, which succeeds because it has nothing to upload.</summary>
    public static AssetUploadReport Empty { get; } = new([]);

    /// <summary>Returns <see langword="true"/> when every referenced payload is available to the service.</summary>
    public bool Succeeded => Assets.All(static asset => asset.Succeeded);

    /// <summary>The number of payloads this step streamed to the service.</summary>
    public int UploadedCount => Assets.Count(static asset => asset.State == AssetUploadState.Uploaded);

    /// <summary>The number of payloads the service already stored.</summary>
    public int AlreadyStoredCount => Assets.Count(static asset => asset.State == AssetUploadState.AlreadyStored);

    /// <summary>The assets that prevented the publish from continuing.</summary>
    public ImmutableArray<AssetUploadOutcome> Failures =>
        [.. Assets.Where(static asset => !asset.Succeeded)];

    /// <summary>A one-line summary for the shell status line.</summary>
    public string Summary =>
        Assets.Length == 0
            ? "No asset payloads referenced."
            : FormattableString.Invariant(
                $"{UploadedCount} uploaded · {AlreadyStoredCount} already stored · {Failures.Length} failed");

    /// <summary>Describes every failure, one per line.</summary>
    /// <returns>The failure detail, or the summary when every payload is available.</returns>
    public string DescribeFailures() =>
        Failures.Length == 0
            ? Summary
            : string.Join(
                Environment.NewLine,
                Failures.Select(static asset => FormattableString.Invariant(
                    $"{asset.Hash.ToHex()[..12]}… · {asset.State} · {asset.Message}")));
}

/// <summary>
/// The pre-publish asset upload step.
/// </summary>
/// <remarks>
/// <para>
/// A draft references assets by content hash. Before the content service stores a revision, every
/// referenced hash that the service does not already have must be streamed to it. The step asks the
/// service which hashes exist, streams the missing payloads from <see cref="IAssetPayloadStore"/> in
/// hash order, and verifies each payload while it is on the wire.
/// </para>
/// <para>
/// The step never publishes anything. A failed upload therefore leaves the live revision untouched: the
/// caller stops before it asks the service to store the draft. Every outcome is reported per asset so
/// the shell can name the exact payload that blocked the publish.
/// </para>
/// </remarks>
public sealed class AssetUploadService
{
    private readonly IContentServiceGateway _gateway;
    private readonly IAssetPayloadStore _payloads;

    /// <summary>Creates the upload step.</summary>
    /// <param name="gateway">The content service gateway.</param>
    /// <param name="payloads">The editor-owned payload store.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public AssetUploadService(IContentServiceGateway gateway, IAssetPayloadStore payloads)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(payloads);

        _gateway = gateway;
        _payloads = payloads;
    }

    /// <summary>Uploads every referenced payload the service does not already store.</summary>
    /// <param name="referenced">The content hashes the draft references. Duplicates are collapsed.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>One outcome per referenced hash, in hash order.</returns>
    /// <exception cref="OperationCanceledException">The token is cancelled.</exception>
    public async Task<AssetUploadReport> UploadMissingAsync(
        IEnumerable<ContentHash> referenced,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(referenced);

        var hashes = referenced
            .Where(static hash => hash != ContentHash.Empty)
            .Distinct()
            .OrderBy(static hash => hash.ToHex(), StringComparer.Ordinal)
            .ToArray();

        var outcomes = ImmutableArray.CreateBuilder<AssetUploadOutcome>(hashes.Length);
        foreach (var hash in hashes)
        {
            ct.ThrowIfCancellationRequested();
            outcomes.Add(await UploadOneAsync(hash, ct).ConfigureAwait(false));
        }

        return new AssetUploadReport(outcomes.ToImmutable());
    }

    /// <summary>Streams one payload and verifies its content hash while it is uploaded.</summary>
    /// <param name="expected">The content hash the payload must have.</param>
    /// <param name="content">The payload stream. It is read to the end and is not disposed.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The outcome of the upload.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">The token is cancelled.</exception>
    public async Task<AssetUploadOutcome> UploadAsync(
        ContentHash expected,
        Stream content,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (expected == ContentHash.Empty)
        {
            throw new ArgumentException(
                "An upload requires a non-empty content hash.",
                nameof(expected));
        }

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        using var hashing = new HashingReadStream(content);
        try
        {
            await _gateway.UploadAssetAsync(expected, hashing, ct).ConfigureAwait(false);
        }
        catch (EditorContentServiceException exception)
        {
            return new AssetUploadOutcome(
                expected,
                AssetUploadState.Failed,
                FormattableString.Invariant($"The service refused the upload ({exception.ErrorCode}): {exception.Message}"));
        }
        catch (EditorContentConflictException exception)
        {
            return new AssetUploadOutcome(expected, AssetUploadState.Failed, exception.Message);
        }

        var actual = hashing.Complete();
        return actual == expected
            ? new AssetUploadOutcome(
                expected,
                AssetUploadState.Uploaded,
                FormattableString.Invariant($"Uploaded {expected.ToHex()[..12]}…"))
            : new AssetUploadOutcome(
                expected,
                AssetUploadState.HashMismatch,
                FormattableString.Invariant(
                    $"The payload hashes to {actual.ToHex()[..12]}… but the descriptor declares {expected.ToHex()[..12]}…"));
    }

    /// <summary>Resolves whether the service already stores a payload, then uploads it when missing.</summary>
    /// <param name="hash">The content hash.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The outcome for the payload.</returns>
    private async Task<AssetUploadOutcome> UploadOneAsync(ContentHash hash, CancellationToken ct)
    {
        bool stored;
        try
        {
            stored = await _gateway.HasAssetAsync(hash, ct).ConfigureAwait(false);
        }
        catch (EditorContentServiceException exception)
        {
            return new AssetUploadOutcome(
                hash,
                AssetUploadState.Failed,
                FormattableString.Invariant($"The service could not answer the asset query ({exception.ErrorCode}): {exception.Message}"));
        }
        catch (EditorContentConflictException exception)
        {
            return new AssetUploadOutcome(hash, AssetUploadState.Failed, exception.Message);
        }

        if (stored)
        {
            return new AssetUploadOutcome(
                hash,
                AssetUploadState.AlreadyStored,
                FormattableString.Invariant($"Already stored {hash.ToHex()[..12]}…"));
        }

        if (!_payloads.TryOpen(hash, out var content))
        {
            return new AssetUploadOutcome(
                hash,
                AssetUploadState.MissingPayload,
                FormattableString.Invariant(
                    $"The editor holds no payload for {hash.ToHex()[..12]}…, so the publish cannot continue."));
        }

        using (content)
        {
            return await UploadAsync(hash, content, ct).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// A payload store that holds nothing.
/// </summary>
/// <remarks>
/// Used when a session was created without a store, for example in a headless test. It never invents
/// bytes: a missing payload is reported as <see cref="AssetUploadState.MissingPayload"/>.
/// </remarks>
public sealed class EmptyAssetPayloadStore : IAssetPayloadStore
{
    /// <summary>A shared instance.</summary>
    public static EmptyAssetPayloadStore Instance { get; } = new();

    /// <inheritdoc />
    public IReadOnlyCollection<ContentHash> Hashes => [];

    /// <inheritdoc />
    public ContentHash Register(ReadOnlySpan<byte> bytes) => ContentHash.From(bytes);

    /// <inheritdoc />
    public bool Contains(ContentHash hash) => false;

    /// <inheritdoc />
    public bool TryOpen(ContentHash hash, [NotNullWhen(true)] out Stream? content)
    {
        content = null;
        return false;
    }
}
