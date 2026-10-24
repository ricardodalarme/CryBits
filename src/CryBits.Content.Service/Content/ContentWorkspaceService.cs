using System.Collections.Immutable;
using System.Text.Json;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Store;
using CryBits.Content.Workspace;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Editing;
using CryBits.Content.Workspace.Serialization;
using CryBits.Content.Workspace.Validation;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using Microsoft.EntityFrameworkCore;
using RevisionState = CryBits.Content.Service.Persistence.RevisionStatus;

namespace CryBits.Content.Service.Content;

/// <summary>A reconstructed workspace draft.</summary>
/// <param name="Id">The workspace identity.</param>
/// <param name="BaseRevision">The revision the draft opened against.</param>
/// <param name="DraftRevision">The revision the draft reports.</param>
/// <param name="AssetHashes">The assets the draft references.</param>
/// <param name="BaseUiDocuments">The UI documents carried by the immutable base bundle.</param>
/// <param name="Workspace">The live in-memory workspace.</param>
public sealed record WorkspaceState(
    Guid Id,
    ContentRevision BaseRevision,
    ContentRevision DraftRevision,
    ImmutableArray<ContentHash> AssetHashes,
    ImmutableArray<CryBits.Content.Workspace.Documents.UiDocument> BaseUiDocuments,
    ContentWorkspace Workspace);

/// <summary>
/// Opens, persists, and replays content workspace drafts.
/// </summary>
/// <remarks>
/// <para>
/// A draft is stored as <c>(base revision, serialized edit log, asset references)</c>. Reopening reads
/// the immutable base bundle, decodes it into a snapshot, replays the edit log in order, and assigns
/// the stored draft revision. The base bundle is therefore the single provenance record and a draft
/// never duplicates a snapshot.
/// </para>
/// <para>
/// Saves are optimistic: the caller states the base revision it edited, and the row version catches
/// two concurrent saves of the same workspace. A rejected save changes nothing.
/// </para>
/// </remarks>
public sealed class ContentWorkspaceService
{
    private readonly IDbContextFactory<ContentServiceDbContext> _contexts;
    private readonly IContentBundleStore _bundles;
    private readonly IContentAssetStore _assets;
    private readonly TimeProvider _time;

    /// <summary>Creates the workspace service.</summary>
    /// <param name="contexts">The content database context factory.</param>
    /// <param name="bundles">The bundle store.</param>
    /// <param name="assets">The source asset store.</param>
    /// <param name="time">The clock used for row timestamps.</param>
    public ContentWorkspaceService(
        IDbContextFactory<ContentServiceDbContext> contexts,
        IContentBundleStore bundles,
        IContentAssetStore assets,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(bundles);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(time);

        _contexts = contexts;
        _bundles = bundles;
        _assets = assets;
        _time = time;
    }

    /// <summary>Opens a draft against a base revision.</summary>
    /// <param name="baseRevision">The base revision, or empty to use the live revision.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The new workspace, or a stable failure.</returns>
    public async Task<Result<WorkspaceState>> OpenAsync(
        ContentRevision baseRevision,
        string actor,
        CancellationToken ct)
    {
        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);

        var resolved = await ResolveBaseAsync(context, baseRevision, ct).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<WorkspaceState>.Fail(resolved.Error);
        }

        var decoded = await LoadBundleAsync(resolved.Value, ct).ConfigureAwait(false);
        if (decoded.IsFailure)
        {
            return Result<WorkspaceState>.Fail(decoded.Error);
        }

        var draftRevision = ContentRevision.New();
        var workspace = ContentWorkspace.Open(decoded.Value.Snapshot);
        workspace.AssignDraftRevision(draftRevision);

        var entity = new WorkspaceEntity
        {
            Id = Guid.CreateVersion7(),
            BaseRevision = resolved.Value.Value,
            DraftRevision = draftRevision.Value,
            EditsJson = "[]",
            AssetHashesJson = "[]",
            Version = 0,
            CreatedBy = actor,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        };

        context.Workspaces.Add(entity);
        await context.SaveChangesAsync(ct).ConfigureAwait(false);

        return Result<WorkspaceState>.Ok(
            new WorkspaceState(
                entity.Id,
                resolved.Value,
                draftRevision,
                [],
                decoded.Value.UiDocuments,
                workspace));
    }

    /// <summary>Loads and replays one workspace.</summary>
    /// <param name="id">The workspace identity.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The reconstructed workspace, or a stable failure.</returns>
    public async Task<Result<WorkspaceState>> LoadAsync(Guid id, CancellationToken ct)
    {
        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var entity = await context.Workspaces.AsNoTracking()
            .SingleOrDefaultAsync(workspace => workspace.Id == id, ct)
            .ConfigureAwait(false);
        if (entity is null)
        {
            return Result<WorkspaceState>.Fail(MissingWorkspace(id));
        }

        return await ReconstructAsync(context, entity, ct).ConfigureAwait(false);
    }

    /// <summary>Appends edits to a draft and persists the new log.</summary>
    /// <param name="id">The workspace identity.</param>
    /// <param name="baseRevision">The base revision the caller edited.</param>
    /// <param name="edits">The edits to append.</param>
    /// <param name="assetHashes">The additional assets the draft references.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The updated workspace, or a stable failure.</returns>
    public async Task<Result<WorkspaceState>> SaveDraftAsync(
        Guid id,
        ContentRevision baseRevision,
        ImmutableArray<WorkspaceEdit> edits,
        ImmutableArray<ContentHash> assetHashes,
        CancellationToken ct)
    {
        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var entity = await context.Workspaces
            .SingleOrDefaultAsync(workspace => workspace.Id == id, ct)
            .ConfigureAwait(false);
        if (entity is null)
        {
            return Result<WorkspaceState>.Fail(MissingWorkspace(id));
        }

        if (new ContentRevision(entity.BaseRevision) != baseRevision)
        {
            return Result<WorkspaceState>.Fail(
                new Error(
                    ContentServiceErrorCodes.Conflict,
                    FormattableString.Invariant(
                        $"The workspace base is '{entity.BaseRevision:D}', not '{baseRevision.Value:D}'.")));
        }

        var existing = WorkspaceEditCodec.Deserialize(entity.EditsJson);
        if (existing.IsFailure)
        {
            return Result<WorkspaceState>.Fail(
                new Error(ContentServiceErrorCodes.Conflict, existing.Error.Message));
        }

        var all = existing.Value.AddRange(edits);
        var reconstructed = await ReconstructWithAsync(context, entity, all, ct).ConfigureAwait(false);
        if (reconstructed.IsFailure)
        {
            return reconstructed;
        }

        var hashes = ParseHashes(entity.AssetHashesJson);
        var distinct = new HashSet<ContentHash>(hashes);
        foreach (var hash in assetHashes)
        {
            if (hash == ContentHash.Empty)
            {
                continue;
            }

            if (!await _assets.ExistsAsync(hash, ct).ConfigureAwait(false))
            {
                return Result<WorkspaceState>.Fail(
                    new Error(
                        ContentServiceErrorCodes.NotFound,
                        FormattableString.Invariant($"The asset '{hash.ToHex()}' is not uploaded.")));
            }

            distinct.Add(hash);
        }

        var orderedHashes = distinct.ToImmutableArray();
        entity.EditsJson = WorkspaceEditCodec.Serialize(all);
        entity.AssetHashesJson = JsonSerializer.Serialize(
            orderedHashes.Select(static hash => hash.ToHex()).ToArray());
        entity.Version++;
        entity.UpdatedAt = _time.GetUtcNow();

        try
        {
            await context.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<WorkspaceState>.Fail(
                new Error(
                    ContentServiceErrorCodes.Conflict,
                    "Another save changed this workspace; reopen it and retry."));
        }

        return Result<WorkspaceState>.Ok(
            new WorkspaceState(
                entity.Id,
                new ContentRevision(entity.BaseRevision),
                new ContentRevision(entity.DraftRevision),
                orderedHashes,
                reconstructed.Value.BaseUiDocuments,
                reconstructed.Value.Workspace));
    }

    /// <summary>Reconstructs the workspace of a persisted draft.</summary>
    /// <param name="context">The content database context.</param>
    /// <param name="entity">The persisted draft.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The reconstructed workspace.</returns>
    public async Task<Result<WorkspaceState>> ReconstructAsync(
        ContentServiceDbContext context,
        WorkspaceEntity entity,
        CancellationToken ct)
    {
        var edits = WorkspaceEditCodec.Deserialize(entity.EditsJson);
        return edits.IsFailure
            ? Result<WorkspaceState>.Fail(
                new Error(ContentServiceErrorCodes.Conflict, edits.Error.Message))
            : await ReconstructWithAsync(context, entity, edits.Value, ct).ConfigureAwait(false);
    }

    /// <summary>Resolves the base revision of an open request.</summary>
    /// <param name="context">The content database context.</param>
    /// <param name="requested">The requested revision, or empty.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The revision to open against.</returns>
    public async Task<Result<ContentRevision>> ResolveBaseAsync(
        ContentServiceDbContext context,
        ContentRevision requested,
        CancellationToken ct)
    {
        if (!requested.IsEmpty)
        {
            var row = await context.Revisions.AsNoTracking()
                .SingleOrDefaultAsync(revision => revision.Revision == requested.Value, ct)
                .ConfigureAwait(false);
            if (row is null || row.Status == RevisionState.Failed || string.IsNullOrEmpty(row.BundleHash))
            {
                return Result<ContentRevision>.Fail(
                    new Error(
                        ContentServiceErrorCodes.NotFound,
                        FormattableString.Invariant($"The base revision '{requested.Value:D}' is not an openable revision.")));
            }

            return await _bundles.ExistsAsync(requested, ct).ConfigureAwait(false)
                ? Result<ContentRevision>.Ok(requested)
                : Result<ContentRevision>.Fail(
                    new Error(
                        ContentServiceErrorCodes.Unavailable,
                        FormattableString.Invariant($"The bundle for revision '{requested.Value:D}' is missing.")));
        }

        var live = await context.LivePointers.AsNoTracking()
            .SingleOrDefaultAsync(pointer => pointer.Id == LivePointerEntity.SingletonId, ct)
            .ConfigureAwait(false);
        if (live?.Revision is { } liveRevision)
        {
            var candidate = new ContentRevision(liveRevision);
            var row = await context.Revisions.AsNoTracking()
                .SingleOrDefaultAsync(revision => revision.Revision == liveRevision, ct)
                .ConfigureAwait(false);
            if (row is not null &&
                row.Status != RevisionState.Failed &&
                !string.IsNullOrEmpty(row.BundleHash) &&
                await _bundles.ExistsAsync(candidate, ct).ConfigureAwait(false))
            {
                return Result<ContentRevision>.Ok(candidate);
            }
        }

        var latest = await context.Revisions.AsNoTracking()
            .Where(revision => revision.Status != RevisionState.Failed && revision.BundleHash != string.Empty)
            .OrderByDescending(revision => revision.CreatedAtUnixMilliseconds)
            .Select(revision => revision.Revision)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        if (latest == Guid.Empty)
        {
            return Result<ContentRevision>.Ok(ContentRevision.Empty);
        }

        var latestRevision = new ContentRevision(latest);
        return await _bundles.ExistsAsync(latestRevision, ct).ConfigureAwait(false)
            ? Result<ContentRevision>.Ok(latestRevision)
            : Result<ContentRevision>.Fail(
                new Error(ContentServiceErrorCodes.Unavailable, "The latest revision has no stored bundle."));
    }

    private async Task<Result<WorkspaceState>> ReconstructWithAsync(
        ContentServiceDbContext context,
        WorkspaceEntity entity,
        ImmutableArray<WorkspaceEdit> edits,
        CancellationToken ct)
    {
        var baseRevision = new ContentRevision(entity.BaseRevision);
        var decoded = baseRevision.IsEmpty
            ? Result<DecodedContentBundle>.Ok(
                new DecodedContentBundle(
                    CryBits.Content.Catalogs.ContentSnapshot.Empty,
                    [],
                    CryBits.Content.Compiler.Assets.AssetSection.Empty))
            : await LoadBundleAsync(baseRevision, ct).ConfigureAwait(false);
        if (decoded.IsFailure)
        {
            return Result<WorkspaceState>.Fail(decoded.Error);
        }

        try
        {
            var workspace = ContentWorkspace.Open(decoded.Value.Snapshot);
            foreach (var edit in edits)
            {
                workspace.Apply(edit);
            }

            workspace.AssignDraftRevision(new ContentRevision(entity.DraftRevision));
            return Result<WorkspaceState>.Ok(
                new WorkspaceState(
                    entity.Id,
                    baseRevision,
                    new ContentRevision(entity.DraftRevision),
                    ParseHashes(entity.AssetHashesJson),
                    decoded.Value.UiDocuments,
                    workspace));
        }
        catch (ArgumentException exception)
        {
            return Result<WorkspaceState>.Fail(
                new Error(
                    ContentServiceErrorCodes.Conflict,
                    "The recorded edit log does not apply to the base revision: " + exception.Message));
        }
    }

    private async Task<Result<DecodedContentBundle>> LoadBundleAsync(
        ContentRevision revision,
        CancellationToken ct)
    {
        var bytes = await _bundles.GetAsync(revision, ct).ConfigureAwait(false);
        if (bytes.IsFailure)
        {
            return Result<DecodedContentBundle>.Fail(
                new Error(ContentServiceErrorCodes.Unavailable, bytes.Error.Message));
        }

        try
        {
            return Result<DecodedContentBundle>.Ok(
                BundleSnapshotReader.Read(bytes.Value.Span, revision));
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
        {
            return Result<DecodedContentBundle>.Fail(
                new Error(ContentServiceErrorCodes.Unavailable, "The base bundle cannot be decoded: " + exception.Message));
        }
    }

    private static ImmutableArray<ContentHash> ParseHashes(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var values = JsonSerializer.Deserialize<string[]>(json) ?? [];
            var hashes = ImmutableArray.CreateBuilder<ContentHash>(values.Length);
            foreach (var value in values)
            {
                try
                {
                    hashes.Add(ContentHash.Parse(value));
                }
                catch (FormatException)
                {
                    // A corrupt reference is ignored for reconstruction; the next save rewrites the set.
                }
            }

            return hashes.MoveToImmutable();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static Error MissingWorkspace(Guid id) =>
        new(
            ContentServiceErrorCodes.NotFound,
            FormattableString.Invariant($"The workspace '{id:D}' does not exist."));
}
