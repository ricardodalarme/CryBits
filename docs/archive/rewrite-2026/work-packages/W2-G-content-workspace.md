# W2-G — Content Workspace, Undo/Redo, Diffs, and Conflict Merge

**Branch:** `feat/w2-g-content-workspace` · **Worktree:** `.slim/worktrees/w2-g-content-workspace`

## Scope

Create `CryBits.Content.Workspace` (references `Core`, `Content`, `Content.Format`,
`Content.Compiler`) and tests:

- `src/CryBits.Content.Workspace/Documents/**`
- `src/CryBits.Content.Workspace/Editing/**`
- `src/CryBits.Content.Workspace/Diffs/**`
- `src/CryBits.Content.Workspace/Validation/**`
- `src/CryBits.Content.Workspace/Publishing/**`
- `tests/CryBits.Content.Tests/Workspace/**`

W2-F must be merged first. Do not edit the solution, props, packages, docs, or
other projects. The orchestrator scaffolds the project and solution entry.

## Purpose

The workspace edits a draft against an immutable base revision without touching
the live catalog. It is the model behind the W9 editors and the W2-H publish
flow.

## Model

```csharp
public sealed class ContentWorkspace
{
    public ContentRevision BaseRevision { get; }
    public ContentSchemaVersion SchemaVersion { get; }
    public bool HasChanges { get; }
    public bool CanUndo { get; }
    public bool CanRedo { get; }
    public IReadOnlyList<DocumentPath> DirtyDocuments { get; }

    public static ContentWorkspace Open(ContentSnapshot baseSnapshot);
    public void Apply(WorkspaceEdit edit);
    public void Undo();
    public void Redo();
    public void RevertAll();
    public ContentSnapshot BuildDraftSnapshot();
    public ValidationReport Validate(CancellationToken ct = default);
    public WorkspaceDiff Diff();
    public ContentCompileResult BuildCandidate(ContentRevision revision);
}
```

- `ContentWorkspace` is pure: no file I/O, no server, no database. A
  `IWorkspaceStore` port (implemented by the editor/content client) persists the
  base and draft.
- `BuildDraftSnapshot` returns an immutable `ContentSnapshot` with the base
  revision until a candidate revision is assigned.
- `BuildCandidate` calls `ContentCompiler.Compile` with a publisher-supplied
  revision and returns the bundle result; it does not promote anything.

## Edits

Typed, immutable commands with reversible old/new values:

- `SetTileEdit(MapId, ChunkCoord, Layer, int LocalIndex, MapTile Value)`
- `SetCollisionEdit(MapId, ChunkCoord, int LocalIndex, bool Blocked)`
- `SetTileAttributeEdit(MapId, ChunkCoord, int LocalIndex, TileAttribute? Value)`
- `AddChunkEdit(MapId, MapChunk)`, `RemoveChunkEdit(MapId, ChunkCoord)`
- `AddNpcPlacementEdit(MapId, NpcPlacement)`, `RemoveNpcPlacementEdit(...)`
- `AddSpawnEdit(MapId, SpawnPoint)`, `RemoveSpawnEdit(...)`
- `AddWarpEdit(MapId, WarpEdge)`, `RemoveWarpEdit(...)`
- `AddDefinitionEdit<T>(T)`, `UpdateDefinitionEdit<T>(ContentId<T>, T)`,
  `RemoveDefinitionEdit<T>(ContentId<T>)`
- `SetRuleEdit(GameRules)`
- `SetLocalizationEdit(string locale, LocalizationKey, string? value)`
- `SetUiDocumentEdit(UiDocumentId, UiDocument)`

Rules:

- Applying an edit validates shape (IDs, bounds, chunk coordinates) and is
  independent per document.
- Undo/redo is a command stack; each command stores enough old state to revert.
- No edit mutates the base snapshot or any immutable catalog.
- A failed edit does not change the stack or dirty state.
- Optional coalescing of rapid tile strokes is allowed but must be explicit.

## Draft materialization

- The workspace stores a change overlay keyed by `DocumentPath` (definition id,
  map id + chunk coord, rules, locale, UI document).
- `BuildDraftSnapshot` applies the overlay to the base catalogs, producing new
  immutable catalogs. Untouched documents share the base instances.
- Empty chunks are removed from the manifest/payload on materialization.
- Determinism: materialization order is irrelevant; the result is canonical.

## Diff

```csharp
public sealed record WorkspaceDiff(
    ImmutableArray<DocumentChange> Changes,
    bool HasConflicts);
```

- `DocumentChange(DocumentPath Path, ChangeKind Kind, ContentHash? Before,
  ContentHash? After)`; chunk changes are per-chunk.
- Stable ordering by path kind/id/coord.
- No content bytes embedded; hashes only.

## Conflict merge

- Each workspace has a `BaseRevision`.
- `WorkspaceMerge.TryMerge(base, local, remote, out merged, out conflicts)`:
  - three-way merge at document granularity;
  - maps merge at chunk granularity;
  - definitions/localization merge per stable ID/key;
  - conflicting chunks/documents are reported, never guessed.
- Publishing a stale base fails with a structured conflict report.
- The content service records the merge author/result.

## Validation

- `Validate` materializes the draft and runs `ContentValidator`; cancellation is
  honored.
- No mutation, no throwing for invalid content; returns a `ValidationReport`.
- Editors can navigate from a diagnostic to a document path.

## Publishing boundary

- `BuildCandidate` runs validation, then compiles the bundle; errors block.
- The result carries bundle bytes/hash, diagnostics, and the revision.
- Upload/promote/rollback live in W2-H; the workspace never talks to a server.

## Tests

- Apply/undo/redo/revert, failed edit leaves state unchanged, coalescing.
- Draft snapshot shares untouched catalogs, canonicalizes chunks, removes empty
  chunks.
- Diff stability and chunk granularity.
- Three-way merge: non-overlapping edits merge; conflicting chunk/document
  reported; stale base rejected.
- Validation cancellation and diagnostics.
- BuildCandidate blocks on errors; deterministic bundle for the same draft.
- No I/O/server/persistence references; no mutable base.

## Acceptance

```bash
dotnet build src/CryBits.Content.Workspace/CryBits.Content.Workspace.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(content): add workspace edits and undo redo`
2. `feat(content): add draft materialization and validation`
3. `feat(content): add workspace diff and conflict merge`
4. `test(content): add workspace determinism and merge coverage`

Each body references `Refs: W2-G`.
