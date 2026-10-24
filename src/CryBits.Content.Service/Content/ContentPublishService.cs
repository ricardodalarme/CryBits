using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using CryBits.Content.Catalogs;
using CryBits.Content.Compiler;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Store;
using CryBits.Content.Validation;
using CryBits.Content.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using Microsoft.EntityFrameworkCore;
using RevisionState = CryBits.Content.Service.Persistence.RevisionStatus;

namespace CryBits.Content.Service.Content;

/// <summary>A published or attempted revision.</summary>
/// <param name="Revision">The revision identity.</param>
/// <param name="ParentRevision">The base revision the content was compiled from.</param>
/// <param name="Status">The lifecycle status.</param>
/// <param name="BundleHash">The bundle hash, or empty for a failed validation.</param>
/// <param name="SchemaHash">The schema identity.</param>
/// <param name="ReportHash">The hash of the serialized validation report.</param>
/// <param name="Report">The validation report.</param>
/// <param name="CreatedAt">When the row was created.</param>
/// <param name="CreatedBy">The publishing actor.</param>
public sealed record PublishedRevision(
    ContentRevision Revision,
    ContentRevision ParentRevision,
    RevisionState Status,
    ContentHash BundleHash,
    ContentHash SchemaHash,
    ContentHash ReportHash,
    ValidationReportDocument Report,
    DateTimeOffset CreatedAt,
    string CreatedBy);

/// <summary>
/// Implements the publish, promote, rollback, and inspection lifecycle of content revisions.
/// </summary>
/// <remarks>
/// <para>
/// Publish validates the draft, materializes a temporary authoring root, compiles it through W2-F,
/// stores the bundle, and records a <see cref="RevisionState.Validated"/> revision. A validation or
/// compile failure records a <see cref="RevisionState.Failed"/> attempt and leaves the previous live
/// revision untouched.
/// </para>
/// <para>
/// Promote is the only operation that moves the live pointer. It archives the previous live revision,
/// marks the target live, moves the pointer, and writes the audit row in one serializable transaction
/// so the single-live invariant cannot be observed half-applied.
/// </para>
/// </remarks>
public sealed class ContentPublishService
{
    private readonly IDbContextFactory<ContentServiceDbContext> _contexts;
    private readonly IContentBundleStore _bundles;
    private readonly IContentAssetStore _assets;
    private readonly ContentWorkspaceService _workspaces;
    private readonly RevisionWatchHub _watch;
    private readonly TimeProvider _time;

    /// <summary>Creates the publish service.</summary>
    /// <param name="contexts">The content database context factory.</param>
    /// <param name="bundles">The bundle store.</param>
    /// <param name="assets">The source asset store.</param>
    /// <param name="workspaces">The workspace service.</param>
    /// <param name="watch">The revision watcher hub.</param>
    /// <param name="time">The clock.</param>
    public ContentPublishService(
        IDbContextFactory<ContentServiceDbContext> contexts,
        IContentBundleStore bundles,
        IContentAssetStore assets,
        ContentWorkspaceService workspaces,
        RevisionWatchHub watch,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(bundles);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(time);

        _contexts = contexts;
        _bundles = bundles;
        _assets = assets;
        _workspaces = workspaces;
        _watch = watch;
        _time = time;
    }

    /// <summary>Validates, compiles, and stores a workspace draft.</summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="requestedRevision">The revision to allocate, or empty to allocate a new one.</param>
    /// <param name="actor">The publishing actor.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The validated revision, or a stable failure.</returns>
    public async Task<Result<PublishedRevision>> PublishAsync(
        Guid workspaceId,
        ContentRevision requestedRevision,
        string actor,
        CancellationToken ct)
    {
        var state = await _workspaces.LoadAsync(workspaceId, ct).ConfigureAwait(false);
        if (state.IsFailure)
        {
            return Result<PublishedRevision>.Fail(state.Error);
        }

        var revision = requestedRevision.IsEmpty ? ContentRevision.New() : requestedRevision;
        if (revision.IsEmpty)
        {
            return Result<PublishedRevision>.Fail(
                new Error(ContentServiceErrorCodes.InvalidArgument, "A revision cannot be empty."));
        }

        var validation = state.Value.Workspace.Validate(revision, ct);
        if (validation.HasErrors)
        {
            var report = ContentReportSerializer.Serialize(validation.Diagnostics, hasErrors: true);
            await RecordFailureAsync(state.Value.BaseRevision, revision, report, actor, ct).ConfigureAwait(false);
            return Result<PublishedRevision>.Fail(
                new Error(
                    ContentServiceErrorCodes.ValidationFailed,
                    FormattableString.Invariant($"The draft has {validation.ErrorCount} validation error(s); revision '{revision.Value:D}' was not published.")));
        }

        if (await _bundles.ExistsAsync(revision, ct).ConfigureAwait(false))
        {
            return Result<PublishedRevision>.Fail(
                new Error(
                    ContentServiceErrorCodes.Conflict,
                    FormattableString.Invariant($"The revision '{revision.Value:D}' already exists.")));
        }

        var snapshot = state.Value.Workspace.BuildDraftSnapshot();
        var materialized = await AuthoringMaterializer.MaterializeAsync(
            snapshot,
            state.Value.Workspace.DraftUiDocuments.ToImmutableArray(),
            _assets,
            snapshot.Assets.Count,
            ct).ConfigureAwait(false);
        if (materialized.IsFailure)
        {
            return Result<PublishedRevision>.Fail(materialized.Error);
        }

        using var root = materialized.Value;
        var output = Path.Combine(root.Root, "content.cbz");
        var compile = ContentCompiler.Compile(
            new ContentCompileRequest(
                root.AuthoringRoot,
                root.AssetRoot,
                revision,
                snapshot.SchemaVersion,
                Strict: true,
                OutputPath: output));

        if (!compile.Success)
        {
            var report = ContentReportSerializer.Serialize(compile.Diagnostics, hasErrors: true);
            await RecordFailureAsync(state.Value.BaseRevision, revision, report, actor, ct).ConfigureAwait(false);
            return Result<PublishedRevision>.Fail(
                new Error(
                    ContentServiceErrorCodes.ValidationFailed,
                    FormattableString.Invariant(
                        $"The draft failed compilation with {compile.Diagnostics.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)} error(s); revision '{revision.Value:D}' was not published.")));
        }

        var bundle = await File.ReadAllBytesAsync(output, ct).ConfigureAwait(false);
        return await StoreRevisionAsync(
            revision,
            state.Value.BaseRevision,
            bundle,
            ContentReportSerializer.Serialize(compile.Diagnostics, hasErrors: false),
            actor,
            state.Value.AssetHashes,
            ct).ConfigureAwait(false);
    }

    /// <summary>Verifies, validates, and stores a bundle compiled by the CLI.</summary>
    /// <param name="revision">The revision the bundle declares.</param>
    /// <param name="bundle">The bundle bytes.</param>
    /// <param name="actor">The publishing actor.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The validated revision, or a stable failure.</returns>
    public async Task<Result<PublishedRevision>> PublishBundleAsync(
        ContentRevision revision,
        ReadOnlyMemory<byte> bundle,
        string actor,
        CancellationToken ct)
    {
        if (revision.IsEmpty)
        {
            return Result<PublishedRevision>.Fail(
                new Error(ContentServiceErrorCodes.InvalidArgument, "A revision cannot be empty."));
        }

        DecodedContentBundle decoded;
        try
        {
            decoded = BundleSnapshotReader.Read(bundle.Span, revision);
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
        {
            return Result<PublishedRevision>.Fail(
                new Error(ContentServiceErrorCodes.InvalidArgument, "The bundle is not valid: " + exception.Message));
        }

        var report = ContentValidator.Validate(decoded.Snapshot);
        if (report.HasErrors)
        {
            return Result<PublishedRevision>.Fail(
                new Error(
                    ContentServiceErrorCodes.ValidationFailed,
                    FormattableString.Invariant($"The bundle has {report.ErrorCount} validation error(s) and was not stored.")));
        }

        var reportDocument = ContentReportSerializer.Serialize(report.Diagnostics, hasErrors: false);
        return await StoreRevisionAsync(
            revision,
            ContentRevision.Empty,
            bundle.ToArray(),
            reportDocument,
            actor,
            [],
            ct).ConfigureAwait(false);
    }

    /// <summary>Promotes a validated or archived revision to live.</summary>
    /// <param name="revision">The revision to promote.</param>
    /// <param name="actor">The publisher.</param>
    /// <param name="rollback">Whether this is a rollback rather than a forward promotion.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The promoted revision, or a stable failure.</returns>
    public Task<Result<PublishedRevision>> PromoteAsync(
        ContentRevision revision,
        string actor,
        bool rollback,
        CancellationToken ct) =>
        PromoteCoreAsync(revision, actor, rollback, ct);

    /// <summary>Lists revisions newest first.</summary>
    /// <param name="offset">The number of rows to skip.</param>
    /// <param name="limit">The page size.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The page and the total count.</returns>
    public async Task<Result<(ImmutableArray<PublishedRevision> Revisions, int Total)>> ListAsync(
        int offset,
        int limit,
        CancellationToken ct)
    {
        offset = Math.Max(0, offset);
        limit = Math.Clamp(limit <= 0 ? 50 : limit, 1, 200);

        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var total = await context.Revisions.AsNoTracking().CountAsync(ct).ConfigureAwait(false);
        var rows = await context.Revisions.AsNoTracking()
            .OrderByDescending(revision => revision.CreatedAtUnixMilliseconds)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var revisions = ImmutableArray.CreateBuilder<PublishedRevision>(rows.Count);
        foreach (var row in rows)
        {
            revisions.Add(ToPublished(row));
        }

        return Result<(ImmutableArray<PublishedRevision>, int)>.Ok((revisions.MoveToImmutable(), total));
    }

    /// <summary>Reads one revision.</summary>
    /// <param name="revision">The revision identity.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The revision, or a stable failure.</returns>
    public async Task<Result<PublishedRevision>> GetAsync(ContentRevision revision, CancellationToken ct)
    {
        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var row = await context.Revisions.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Revision == revision.Value, ct)
            .ConfigureAwait(false);
        return row is null
            ? Result<PublishedRevision>.Fail(MissingRevision(revision))
            : Result<PublishedRevision>.Ok(ToPublished(row));
    }

    /// <summary>Reads the live revision, when one exists.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The live revision, or a not-found failure.</returns>
    public async Task<Result<PublishedRevision>> GetLiveAsync(CancellationToken ct)
    {
        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var pointer = await context.LivePointers.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == LivePointerEntity.SingletonId, ct)
            .ConfigureAwait(false);
        if (pointer?.Revision is not { } live)
        {
            return Result<PublishedRevision>.Fail(
                new Error(ContentServiceErrorCodes.NotFound, "No content revision is live."));
        }

        var row = await context.Revisions.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Revision == live, ct)
            .ConfigureAwait(false);
        return row is null
            ? Result<PublishedRevision>.Fail(MissingRevision(new ContentRevision(live)))
            : Result<PublishedRevision>.Ok(ToPublished(row));
    }

    private async Task<Result<PublishedRevision>> StoreRevisionAsync(
        ContentRevision revision,
        ContentRevision parent,
        byte[] bundle,
        (string Json, ContentHash Hash) report,
        string actor,
        ImmutableArray<ContentHash> referencedAssets,
        CancellationToken ct)
    {
        var stored = await _bundles.PutAsync(revision, bundle, ct).ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result<PublishedRevision>.Fail(
                new Error(ContentServiceErrorCodes.Unavailable, stored.Error.Message));
        }

        var schemaHash = ContentSchemaIdentity.Compute(ContentSchemaVersion.Current);
        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        var entity = new RevisionEntity
        {
            Revision = revision.Value,
            ParentRevision = parent.IsEmpty ? null : parent.Value,
            Status = RevisionState.Validated,
            BundleHash = stored.Value.ToHex(),
            SchemaHash = schemaHash.ToHex(),
            ValidationReportHash = report.Hash.ToHex(),
            ReportJson = report.Json,
            CreatedAt = _time.GetUtcNow(),
            CreatedBy = actor,
        };
        entity.CreatedAtUnixMilliseconds = entity.CreatedAt.ToUnixTimeMilliseconds();

        context.Revisions.Add(entity);

        var references = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hash in referencedAssets)
        {
            if (hash != ContentHash.Empty)
            {
                references.Add(hash.ToHex());
            }
        }

        var decoded = BundleSnapshotReader.Read(bundle, revision);
        foreach (var asset in decoded.Snapshot.Assets.Items)
        {
            if (await _assets.ExistsAsync(asset.ContentHash, ct).ConfigureAwait(false))
            {
                references.Add(asset.ContentHash.ToHex());
            }
        }

        foreach (var hash in references)
        {
            context.RevisionAssets.Add(new RevisionAssetEntity { Revision = revision.Value, AssetHash = hash });
        }

        context.Audit.Add(new AuditEntity
        {
            Revision = revision.Value,
            Action = "publish",
            Actor = actor,
            At = _time.GetUtcNow(),
            DetailJson = JsonSerializer.Serialize(new
            {
                bundleHash = stored.Value.ToHex(),
                parent = parent.IsEmpty ? null : parent.Value.ToString("D"),
            }),
        });

        await context.SaveChangesAsync(ct).ConfigureAwait(false);
        var published = ToPublished(entity);
        _watch.Publish(new RevisionChange("published", revision, ContentRevision.Empty, entity.CreatedAt));
        return Result<PublishedRevision>.Ok(published);
    }

    private async Task<Result<PublishedRevision>> PromoteCoreAsync(
        ContentRevision revision,
        string actor,
        bool rollback,
        CancellationToken ct)
    {
        if (revision.IsEmpty)
        {
            return Result<PublishedRevision>.Fail(
                new Error(ContentServiceErrorCodes.InvalidArgument, "A revision cannot be empty."));
        }

        await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
        await using var transaction = await context.Database
            .BeginTransactionAsync(IsolationLevel.Serializable, ct)
            .ConfigureAwait(false);

        var target = await context.Revisions
            .SingleOrDefaultAsync(candidate => candidate.Revision == revision.Value, ct)
            .ConfigureAwait(false);
        if (target is null)
        {
            return Result<PublishedRevision>.Fail(MissingRevision(revision));
        }

        if (target.Status is not (RevisionState.Validated or RevisionState.Archived or RevisionState.Live))
        {
            return Result<PublishedRevision>.Fail(
                new Error(
                    ContentServiceErrorCodes.Conflict,
                    FormattableString.Invariant($"Revision '{revision.Value:D}' is {target.Status} and cannot be promoted.")));
        }

        var pointer = await context.LivePointers
            .SingleOrDefaultAsync(candidate => candidate.Id == LivePointerEntity.SingletonId, ct)
            .ConfigureAwait(false);
        var previous = pointer?.Revision is { } previousValue ? new ContentRevision(previousValue) : ContentRevision.Empty;

        if (previous == revision)
        {
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            return Result<PublishedRevision>.Fail(
                new Error(
                    ContentServiceErrorCodes.Conflict,
                    FormattableString.Invariant($"Revision '{revision.Value:D}' is already live.")));
        }

        if (previous.Value != Guid.Empty)
        {
            var previousRow = await context.Revisions
                .SingleOrDefaultAsync(candidate => candidate.Revision == previous.Value, ct)
                .ConfigureAwait(false);
            if (previousRow is not null && previousRow.Status == RevisionState.Live)
            {
                previousRow.Status = RevisionState.Archived;
                // Persist the archive before the target becomes live so the filtered unique index
                // never observes two live rows, even transiently inside the transaction.
                await context.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }

        target.Status = RevisionState.Live;
        target.LiveAt = _time.GetUtcNow();

        if (pointer is null)
        {
            pointer = new LivePointerEntity { Id = LivePointerEntity.SingletonId };
            context.LivePointers.Add(pointer);
        }

        pointer.Revision = revision.Value;
        pointer.UpdatedAt = _time.GetUtcNow();
        pointer.UpdatedBy = actor;

        var action = rollback ? "rollback" : "promote";
        context.Audit.Add(new AuditEntity
        {
            Revision = revision.Value,
            Action = action,
            Actor = actor,
            At = _time.GetUtcNow(),
            DetailJson = JsonSerializer.Serialize(new
            {
                previousLive = previous.IsEmpty ? null : previous.Value.ToString("D"),
            }),
        });

        try
        {
            await context.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            return Result<PublishedRevision>.Fail(
                new Error(
                    ContentServiceErrorCodes.Conflict,
                    "The live revision changed concurrently; reload and retry."));
        }

        var change = new RevisionChange(rollback ? "rolled_back" : "promoted", revision, previous, _time.GetUtcNow());
        _watch.Publish(change);
        return Result<PublishedRevision>.Ok(ToPublished(target));
    }

    private async Task RecordFailureAsync(
        ContentRevision parent,
        ContentRevision revision,
        (string Json, ContentHash Hash) report,
        string actor,
        CancellationToken ct)
    {
        try
        {
            await using var context = await _contexts.CreateDbContextAsync(ct).ConfigureAwait(false);
            context.Revisions.Add(new RevisionEntity
            {
                Revision = revision.Value,
                ParentRevision = parent.IsEmpty ? null : parent.Value,
                Status = RevisionState.Failed,
                BundleHash = ContentHash.Empty.ToHex(),
                SchemaHash = ContentSchemaIdentity.Compute(ContentSchemaVersion.Current).ToHex(),
                ValidationReportHash = report.Hash.ToHex(),
                ReportJson = report.Json,
                CreatedAt = _time.GetUtcNow(),
                CreatedBy = actor,
                CreatedAtUnixMilliseconds = _time.GetUtcNow().ToUnixTimeMilliseconds(),
            });
            context.Audit.Add(new AuditEntity
            {
                Revision = revision.Value,
                Action = "publish_failed",
                Actor = actor,
                At = _time.GetUtcNow(),
                DetailJson = "{\"reason\":\"validation_failed\"}",
            });
            await context.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // A concurrent attempt already recorded this revision identity; the original failure stands.
        }
    }

    private static PublishedRevision ToPublished(RevisionEntity entity)
    {
        var report = ContentReportSerializer.Deserialize(entity.ReportJson);
        return new PublishedRevision(
            new ContentRevision(entity.Revision),
            entity.ParentRevision is { } parent ? new ContentRevision(parent) : ContentRevision.Empty,
            entity.Status,
            string.IsNullOrEmpty(entity.BundleHash) ? ContentHash.Empty : ContentHash.Parse(entity.BundleHash),
            string.IsNullOrEmpty(entity.SchemaHash) ? ContentHash.Empty : ContentHash.Parse(entity.SchemaHash),
            string.IsNullOrEmpty(entity.ValidationReportHash) ? ContentHash.Empty : ContentHash.Parse(entity.ValidationReportHash),
            report.IsSuccess ? report.Value : new ValidationReportDocument(false, []),
            entity.CreatedAt,
            entity.CreatedBy);
    }

    private static Error MissingRevision(ContentRevision revision) =>
        new(
            ContentServiceErrorCodes.NotFound,
            FormattableString.Invariant($"The revision '{revision.Value:D}' does not exist."));
}
