using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editors.Services;

namespace CryBits.Editors.Tests;

/// <summary>Deterministic editor fixtures.</summary>
internal static class EditorTestData
{
    /// <summary>The revision every fixture base snapshot reports.</summary>
    public static readonly ContentRevision BaseRevision =
        new(Guid.Parse("c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0"));

    /// <summary>A second revision used as a newer live base.</summary>
    public static readonly ContentRevision OtherRevision =
        new(Guid.Parse("d0d0d0d0-d0d0-d0d0-d0d0-d0d0d0d0d0d0"));

    /// <summary>The localization key staged by the default edit.</summary>
    public static readonly LocalizationKey Key = new("item.test.name");

    /// <summary>An empty but revision-bearing base snapshot.</summary>
    public static ContentSnapshot EmptyBase() => ContentSnapshot.Empty.WithRevision(BaseRevision);

    /// <summary>A localization edit that is valid against an empty base.</summary>
    public static WorkspaceEdit LocalizationEdit() =>
        new SetLocalizationEdit("en", Key, "Sword");

    /// <summary>The shell options used by tests.</summary>
    public static EditorShellOptions Options() => new()
    {
        ServiceAddress = "http://localhost:5180",
        AuditIdentity = "test-editor",
    };
}

/// <summary>A recording content service gateway that never contacts a server.</summary>
internal sealed class FakeContentServiceGateway : IContentServiceGateway
{
    private int _publishedSequence;

    /// <summary>The snapshot returned by <see cref="OpenBaseAsync"/>.</summary>
    public ContentSnapshot BaseSnapshot { get; set; } = EditorTestData.EmptyBase();

    /// <summary>The current live revision. Publish never changes it.</summary>
    public ContentRevision LiveRevision { get; set; } = EditorTestData.BaseRevision;

    /// <summary>The published records, newest last.</summary>
    public List<EditorRevisionRecord> Published { get; } = [];

    /// <summary>The revision records returned by the list operation.</summary>
    public List<EditorRevisionRecord> Revisions { get; } = [];

    /// <summary>The edits supplied by the last publish.</summary>
    public IReadOnlyList<WorkspaceEdit> LastEdits { get; private set; } = [];

    /// <summary>The asset hashes supplied by the last publish.</summary>
    public IReadOnlyList<CryBits.Core.Hashing.ContentHash> LastAssetHashes { get; private set; } = [];

    /// <summary>Throws a conflict from the next publish.</summary>
    public bool ConflictOnPublish { get; set; }

    /// <summary>Throws a compile failure from the next publish.</summary>
    public bool FailPublish { get; set; }

    /// <summary>Throws from the next promote.</summary>
    public bool FailPromote { get; set; }

    /// <summary>Throws from the next rollback.</summary>
    public bool FailRollback { get; set; }

    /// <summary>Throws from the next open.</summary>
    public bool FailOpen { get; set; }

    /// <inheritdoc />
    public Task<ContentSnapshot> OpenBaseAsync(ContentRevision revision, CancellationToken ct = default) =>
        FailOpen
            ? Task.FromException<ContentSnapshot>(
                new EditorContentServiceException("unavailable", "The service is unavailable."))
            : Task.FromResult(BaseSnapshot);

    /// <inheritdoc />
    public Task<EditorRevisionRecord> PublishDraftAsync(
        ContentRevision baseRevision,
        ContentRevision candidateRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<CryBits.Core.Hashing.ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        LastEdits = edits;
        LastAssetHashes = assetHashes;

        if (ConflictOnPublish)
        {
            return Task.FromException<EditorRevisionRecord>(
                new EditorContentConflictException("The workspace base is stale."));
        }

        if (FailPublish)
        {
            return Task.FromException<EditorRevisionRecord>(
                new EditorContentServiceException("validation_failed", "The candidate failed to compile."));
        }

        _publishedSequence++;
        var revision = candidateRevision.IsEmpty
            ? new ContentRevision(Guid.Parse(FormattableString.Invariant($"aaaaaaaa-0000-0000-0000-{_publishedSequence:D12}")))
            : candidateRevision;
        var record = new EditorRevisionRecord(
            revision,
            baseRevision,
            "Validated",
            FormattableString.Invariant($"report-{_publishedSequence}"),
            "test-editor",
            "2026-01-01T00:00:00Z",
            false);
        Published.Add(record);
        return Task.FromResult(record);
    }

    /// <inheritdoc />
    public Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default)
    {
        if (FailPromote)
        {
            return Task.FromException<EditorRevisionRecord>(
                new EditorContentServiceException("conflict", "The revision is not validated."));
        }

        LiveRevision = revision;
        return Task.FromResult(
            new EditorRevisionRecord(
                revision,
                EditorTestData.BaseRevision,
                "Live",
                "report-promoted",
                "test-editor",
                "2026-01-01T00:00:01Z",
                true));
    }

    /// <inheritdoc />
    public Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default)
    {
        if (FailRollback)
        {
            return Task.FromException<EditorRevisionRecord>(
                new EditorContentServiceException("not_found", "The revision does not exist."));
        }

        LiveRevision = revision;
        return Task.FromResult(
            new EditorRevisionRecord(
                revision,
                EditorTestData.BaseRevision,
                "Live",
                "report-rollback",
                "test-editor",
                "2026-01-01T00:00:02Z",
                true));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        CancellationToken ct = default)
    {
        if (Revisions.Count == 0)
        {
            Revisions.AddRange(Published);
            if (Revisions.Count == 0)
            {
                Revisions.Add(
                    new EditorRevisionRecord(
                        LiveRevision,
                        ContentRevision.Empty,
                        "Live",
                        "report-live",
                        "test-editor",
                        "2026-01-01T00:00:00Z",
                        true));
            }
        }

        return Task.FromResult<IReadOnlyList<EditorRevisionRecord>>(Revisions);
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

/// <summary>Opens real sessions over the fake gateway's base snapshot.</summary>
internal sealed class FakeEditorSessionFactory : IEditorWorkspaceSessionFactory
{
    private readonly IContentServiceGateway _gateway;

    /// <summary>Creates the factory.</summary>
    /// <param name="gateway">The gateway the session uses for publish operations.</param>
    public FakeEditorSessionFactory(IContentServiceGateway gateway) => _gateway = gateway;

    /// <summary>The number of open calls.</summary>
    public int Opens { get; private set; }

    /// <inheritdoc />
    public async Task<IEditorWorkspaceSession> OpenAsync(
        ContentRevision baseRevision,
        CancellationToken ct = default)
    {
        Opens++;
        var snapshot = await _gateway.OpenBaseAsync(baseRevision, ct).ConfigureAwait(false);
        return new EditorWorkspaceSession(snapshot, _gateway, "test-editor");
    }
}

/// <summary>A recording dialog port.</summary>
internal sealed class FakeEditorDialogs : IEditorDialogs
{
    /// <summary>The blocking errors shown, in order.</summary>
    public List<(string Title, string Message)> Errors { get; } = [];

    /// <summary>The confirmation prompts shown, in order.</summary>
    public List<(string Title, string Message)> Confirmations { get; } = [];

    /// <summary>The answer returned by <see cref="ConfirmAsync"/>.</summary>
    public bool ConfirmResult { get; set; } = true;

    /// <inheritdoc />
    public Task ShowBlockingErrorAsync(string title, string message, CancellationToken ct = default)
    {
        Errors.Add((title, message));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct = default)
    {
        Confirmations.Add((title, message));
        return Task.FromResult(ConfirmResult);
    }
}
