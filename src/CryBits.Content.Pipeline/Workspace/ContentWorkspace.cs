using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline;
using CryBits.Content.Localization;
using CryBits.Content.Validation;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Publishing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace CryBits.Content.Pipeline.Workspace;

/// <summary>
/// An editable draft of a content snapshot, with reversible edits, validation, diffs, and candidate
/// compilation.
/// </summary>
/// <remarks>
/// <para>
/// A workspace opens against one immutable base snapshot and never mutates it. Edits are stored as a
/// change overlay keyed by <see cref="DocumentPath"/>; the draft snapshot is materialized on demand by
/// applying the overlay to the base catalogs. Untouched documents keep the exact base instances, so
/// opening a workspace is cheap and a draft never copies the whole content set.
/// </para>
/// <para>
/// The workspace is pure: it performs no file, network, database, or server work and holds no
/// compiler configuration. Publishing is expressed as the <see cref="ICandidateCompiler"/> port, which
/// the editor or content host implements with W2-F; the workspace validates the draft, calls the port,
/// and returns its result without promoting anything.
/// </para>
/// <para>
/// Applying an edit either succeeds or rejects the edit with an <see cref="ArgumentException"/> before
/// touching any state. Undo and redo are bounded by the command stack, and reverting all changes
/// returns the workspace to its base revision with no documents dirty.
/// </para>
/// <para>
/// UI documents are workspace documents but not snapshot documents, because the W2-C snapshot model
/// does not carry a UI document catalog. They participate in dirty tracking, undo/redo, diffs, and
/// candidate staging through <see cref="DraftUiDocuments"/> and
/// <see cref="Publishing.CandidateDraft"/>. Conflict merging remains W2-H/W9 ownership until approved
/// snapshots (and the W2-D source format) can carry UI documents; the workspace merge is deliberately
/// snapshot-scoped and never claims to have merged a UI document it cannot see.
/// </para>
/// </remarks>
public sealed class ContentWorkspace : IWorkspaceEditContext
{
    private readonly ContentSnapshot _base;
    private readonly ICandidateCompiler? _compiler;
    private readonly EffectRegistry _effects;
    private readonly Dictionary<DocumentPath, object?> _overlay = [];
    private readonly List<AppliedEdit> _undo = [];
    private readonly List<AppliedEdit> _redo = [];
    private DocumentSet? _baseDocuments;
    private ReadOnlyCollection<DocumentPath>? _dirty;
    private ContentRevision _draftRevision;

    private ContentWorkspace(
        ContentSnapshot baseSnapshot,
        ICandidateCompiler? compiler,
        EffectRegistry? effects)
    {
        _base = baseSnapshot;
        _compiler = compiler;
        _effects = effects ?? EffectRegistry.BuiltIn;
        _draftRevision = baseSnapshot.Revision;
    }

    /// <summary>The published revision the workspace opened against.</summary>
    public ContentRevision BaseRevision => _base.Revision;

    /// <summary>The immutable base snapshot. The workspace never mutates it.</summary>
    public ContentSnapshot BaseSnapshot => _base;

    /// <summary>The content model version of the base snapshot.</summary>
    public ContentSchemaVersion SchemaVersion => _base.SchemaVersion;

    /// <summary>The revision the draft snapshot reports.</summary>
    /// <remarks>
    /// The value starts as <see cref="BaseRevision"/> and changes only when the host calls
    /// <see cref="AssignDraftRevision"/>. <see cref="BuildCandidate"/> uses the candidate revision it
    /// is given without changing this value, so a failed candidate build leaves the draft identity
    /// untouched.
    /// </remarks>
    public ContentRevision DraftRevision => _draftRevision;

    /// <summary>Returns <see langword="true"/> when at least one document is dirty.</summary>
    public bool HasChanges => _overlay.Count > 0;

    /// <summary>Returns <see langword="true"/> when there is an edit to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Returns <see langword="true"/> when there is an undone edit to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The dirty documents in stable path order.</summary>
    public IReadOnlyList<DocumentPath> DirtyDocuments => _dirty ??= BuildDirtyDocuments();

    /// <summary>The UI documents the draft holds, in identity order.</summary>
    /// <remarks>
    /// UI documents are not part of <see cref="ContentSnapshot"/> yet. They are exposed here so the
    /// host can stage them alongside the draft snapshot.
    /// </remarks>
    public IReadOnlyList<UiDocument> DraftUiDocuments => BuildUiDocuments();

    /// <summary>Opens a workspace against a base snapshot.</summary>
    /// <param name="baseSnapshot">The immutable snapshot to edit against.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects during validation, or <see langword="null"/> for
    /// <see cref="EffectRegistry.BuiltIn"/>.
    /// </param>
    /// <returns>An empty workspace with no changes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="baseSnapshot"/> is <see langword="null"/>.</exception>
    public static ContentWorkspace Open(ContentSnapshot baseSnapshot, EffectRegistry? effects = null)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        return new ContentWorkspace(baseSnapshot, null, effects);
    }

    /// <summary>Opens a workspace against a base snapshot with a candidate compiler.</summary>
    /// <param name="baseSnapshot">The immutable snapshot to edit against.</param>
    /// <param name="candidateCompiler">The host port used by <see cref="BuildCandidate"/>.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects during validation, or <see langword="null"/> for
    /// <see cref="EffectRegistry.BuiltIn"/>.
    /// </param>
    /// <returns>An empty workspace with no changes.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static ContentWorkspace Open(
        ContentSnapshot baseSnapshot,
        ICandidateCompiler candidateCompiler,
        EffectRegistry? effects = null)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        ArgumentNullException.ThrowIfNull(candidateCompiler);

        return new ContentWorkspace(baseSnapshot, candidateCompiler, effects);
    }

    /// <summary>Assigns the revision that <see cref="BuildDraftSnapshot"/> will report.</summary>
    /// <param name="revision">The draft revision. It must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <remarks>
    /// A workspace opened against <see cref="ContentSnapshot.Empty"/> has no base revision, yet a
    /// snapshot that holds content must carry a non-empty revision. Assign one before materializing
    /// the first draft.
    /// </remarks>
    public void AssignDraftRevision(ContentRevision revision)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A draft revision must be non-empty.", nameof(revision));
        }

        _draftRevision = revision;
    }

    /// <summary>Applies one edit and records it in the undo stack.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <exception cref="ArgumentNullException"><paramref name="edit"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The edit is not applicable to the current draft.</exception>
    public void Apply(WorkspaceEdit edit) => Apply(edit, coalesceWithPrevious: false);

    /// <summary>Applies one edit, optionally coalescing a tile stroke into the previous edit.</summary>
    /// <param name="edit">The edit to apply.</param>
    /// <param name="coalesceWithPrevious">
    /// When <see langword="true"/> and the previous applied edit is a <see cref="SetTileEdit"/> on the
    /// same chunk, layer, and an adjacent local index, the two edits become one undo entry.
    /// Coalescing is explicit so a caller can opt out for scripted or non-stroke edits.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="edit"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The edit is not applicable to the current draft.</exception>
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious)
    {
        ArgumentNullException.ThrowIfNull(edit);
        edit.Validate();

        var before = ReadValue(edit.Path);
        var after = edit.ApplyTo(this, before);
        if (after is not null && before is not null && after.GetType() != before.GetType())
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The edit for '{edit.Path}' changed the document type."));
        }

        if (coalesceWithPrevious && _undo.Count > 0 && CanCoalesce(_undo[^1], edit))
        {
            var previous = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Clear();

            if (DocumentFingerprint.Same(edit.Path, after, previous.Before))
            {
                SetValue(edit.Path, after);
                return;
            }

            // Re-anchor the stroke on the newest edit while keeping the original Before, so a
            // three-or-more-tile stroke stays one undo entry instead of splitting at the anchor.
            _undo.Add(previous with { Edit = edit, After = after });
            SetValue(edit.Path, after);
            return;
        }

        if (DocumentFingerprint.Same(edit.Path, before, after))
        {
            return;
        }

        _undo.Add(new AppliedEdit(edit, edit.Path, before, after));
        _redo.Clear();
        SetValue(edit.Path, after);
    }

    /// <summary>Reverts the most recent edit.</summary>
    /// <remarks>Undoing when there is nothing to undo is a no-op.</remarks>
    public void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        var command = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        SetValue(command.Path, command.Before);
        _redo.Add(command);
    }

    /// <summary>Reapplies the most recently undone edit.</summary>
    /// <remarks>Redoing when there is nothing to redo is a no-op.</remarks>
    public void Redo()
    {
        if (_redo.Count == 0)
        {
            return;
        }

        var command = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        SetValue(command.Path, command.After);
        _undo.Add(command);
    }

    /// <summary>Removes every change and clears the undo and redo stacks.</summary>
    /// <remarks>The draft revision returns to <see cref="BaseRevision"/>.</remarks>
    public void RevertAll()
    {
        _overlay.Clear();
        _undo.Clear();
        _redo.Clear();
        _draftRevision = _base.Revision;
        _dirty = null;
    }

    /// <summary>Materializes the current draft as an immutable snapshot.</summary>
    /// <returns>
    /// The base snapshot itself when nothing changed; otherwise a new snapshot whose catalogs are
    /// rebuilt only where a document changed.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The base snapshot has no revision, the draft holds content, and
    /// <see cref="AssignDraftRevision"/> was not called. <see cref="Validate(CancellationToken)"/>
    /// returns a revision-required report instead of throwing for the same condition.
    /// </exception>
    public ContentSnapshot BuildDraftSnapshot() => Materialize(_draftRevision);

    /// <summary>Validates the materialized draft under <see cref="DraftRevision"/>.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// The validation result, ordered errors first. When the draft has changes and no revision is
    /// available, the result carries <see cref="Validation.WorkspaceValidationCodes.RevisionRequired"/>
    /// instead of throwing.
    /// </returns>
    /// <exception cref="OperationCanceledException">The token is cancelled.</exception>
    /// <remarks>
    /// Validation never mutates the draft and never throws for invalid or unmaterializable content;
    /// every problem becomes a diagnostic. Cancellation is observed before and after the validator
    /// pass.
    /// </remarks>
    public WorkspaceValidationResult Validate(CancellationToken ct = default) =>
        Validate(_draftRevision.IsEmpty ? _base.Revision : _draftRevision, ct);

    /// <summary>Validates the draft under an explicit revision.</summary>
    /// <param name="revision">The revision to materialize under. The empty revision means "none".</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// The validator report, or a revision-required result when the draft holds changes and
    /// <paramref name="revision"/> is empty.
    /// </returns>
    /// <exception cref="OperationCanceledException">The token is cancelled.</exception>
    /// <remarks>
    /// This overload never throws for unmaterializable content. <see cref="BuildDraftSnapshot"/> is the
    /// throwing surface: it cannot produce a content-bearing snapshot without a revision.
    /// </remarks>
    public WorkspaceValidationResult Validate(ContentRevision revision, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (revision.IsEmpty && _overlay.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            return WorkspaceValidationResult.MissingRevision();
        }

        var result = WorkspaceValidationResult.FromReport(
            ContentValidator.Validate(Materialize(revision), _effects));
        ct.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Returns the document diff of the draft against the base snapshot.</summary>
    /// <returns>The stable diff. A draft with no changes returns an empty diff.</returns>
    public WorkspaceDiff Diff() => WorkspaceDiffBuilder.Build(BaseDocuments, _overlay);

    /// <summary>Validates the draft and compiles a candidate bundle through the host port.</summary>
    /// <param name="revision">The candidate revision the caller assigns. It must not be empty.</param>
    /// <returns>
    /// The port's compile result, or a blocked result carrying the validation diagnostics when the
    /// draft has errors. Nothing is promoted.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="revision"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">
    /// The workspace was opened without an <see cref="ICandidateCompiler"/>.
    /// </exception>
    public ContentCompileResult BuildCandidate(ContentRevision revision)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A candidate revision must be non-empty.", nameof(revision));
        }

        if (_compiler is null)
        {
            throw new InvalidOperationException(
                "The workspace has no candidate compiler. Open it with an ICandidateCompiler to build a candidate.");
        }

        var draft = Materialize(revision);
        var report = ContentValidator.Validate(draft, _effects);
        if (report.HasErrors)
        {
            return new ContentCompileResult(
                false,
                revision,
                ContentHash.Empty,
                ContentSchemaIdentity.Compute(SchemaVersion),
                ImmutableArray.CreateRange(report.Diagnostics),
                null);
        }

        return _compiler.Compile(
            new CandidateDraft(draft, BuildUiDocuments()),
            revision);
    }

    /// <summary>Resolves a validation diagnostic source to the document an editor should open.</summary>
    /// <param name="diagnostic">The diagnostic to resolve.</param>
    /// <param name="path">The resolved document path when the source is addressable.</param>
    /// <returns><see langword="true"/> when the diagnostic names an editable document.</returns>
    public bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path)
    {
        if (!WorkspaceDiagnosticTargets.TryResolve(
            diagnostic.Source,
            _base.Localization.FallbackLocale,
            out path))
        {
            return false;
        }

        if (path.Kind == DocumentKind.Localization)
        {
            path = DocumentPath.Localization(
                ResolveLocalizationLocale(path.Key, path.Locale),
                path.Key);
        }

        return true;
    }

    bool IWorkspaceEditContext.TryGetDocument(DocumentPath path, out object? value) =>
        TryReadValue(path, out value);

    private DocumentSet BaseDocuments => _baseDocuments ??= DocumentSet.FromSnapshot(_base);

    /// <summary>
    /// Reads the current value of a document, normalizing an overlay null (a tombstone) to "absent".
    /// </summary>
    private bool TryReadValue(DocumentPath path, out object? value)
    {
        if (_overlay.TryGetValue(path, out value))
        {
            return value is not null;
        }

        return BaseDocuments.TryGetValue(path, out value) && value is not null;
    }

    private object? ReadValue(DocumentPath path) =>
        TryReadValue(path, out var value) ? value : null;

    private ContentSnapshot Materialize(ContentRevision revision)
    {
        if (_overlay.Count == 0)
        {
            return revision == _base.Revision ? _base : _base.WithRevision(revision);
        }

        if (revision.IsEmpty)
        {
            throw new InvalidOperationException(
                "A workspace with changes cannot materialize against the empty revision. Assign a draft revision first.");
        }

        return ContentMaterializer.Materialize(_base, _overlay, revision);
    }

    private void SetValue(DocumentPath path, object? value)
    {
        var baseValue = BaseDocuments.TryGetValue(path, out var existing) ? existing : null;
        if (DocumentFingerprint.Same(path, value, baseValue))
        {
            _overlay.Remove(path);
        }
        else
        {
            _overlay[path] = value;
        }

        _dirty = null;
    }

    private ImmutableArray<UiDocument> BuildUiDocuments()
    {
        var documents = ImmutableArray.CreateBuilder<UiDocument>();
        foreach (var pair in _overlay)
        {
            if (pair.Key.Kind == DocumentKind.UiDocument && pair.Value is UiDocument document)
            {
                documents.Add(document);
            }
        }

        documents.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        return documents.ToImmutable();
    }

    /// <summary>
    /// Chooses the locale an editor should open for a bare localization diagnostic key.
    /// </summary>
    /// <remarks>
    /// W2-D currently reports a bare key, so the locale is not in the source. The resolver inspects the
    /// current draft and prefers a locale whose entry is missing or blank; the fallback locale wins a
    /// tie because that is the validator's completeness baseline. W2-D should eventually include the
    /// locale in the source format.
    /// </remarks>
    private string ResolveLocalizationLocale(LocalizationKey key, string fallbackLocale)
    {
        var locales = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var locale in _base.Localization.SortedLocales)
        {
            locales.Add(locale);
        }

        foreach (var path in _overlay.Keys)
        {
            if (path.Kind == DocumentKind.Localization)
            {
                locales.Add(path.Locale);
            }
        }

        string? blank = null;
        foreach (var locale in locales)
        {
            var path = DocumentPath.Localization(locale, key);
            var value = ReadValue(path) as string;
            if (string.IsNullOrWhiteSpace(value))
            {
                if (string.Equals(locale, fallbackLocale, StringComparison.Ordinal))
                {
                    return locale;
                }

                blank ??= locale;
            }
        }

        return blank ?? fallbackLocale;
    }

    private ReadOnlyCollection<DocumentPath> BuildDirtyDocuments()
    {
        var paths = new DocumentPath[_overlay.Count];
        var index = 0;
        foreach (var path in _overlay.Keys)
        {
            paths[index++] = path;
        }

        Array.Sort(paths);
        return Array.AsReadOnly(paths);
    }

    private static bool CanCoalesce(AppliedEdit previous, WorkspaceEdit edit) =>
        previous.Path == edit.Path &&
        previous.Edit is SetTileEdit before &&
        edit is SetTileEdit after &&
        before.Layer == after.Layer &&
        before.LocalIndex - after.LocalIndex is 1 or -1;

    private sealed record AppliedEdit(
        WorkspaceEdit Edit,
        DocumentPath Path,
        object? Before,
        object? After);
}
