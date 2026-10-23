# W2-C — Immutable Content Snapshot

**Branch:** `feat/w2-c-content-snapshot` · **Worktree:** `.slim/worktrees/w2-c-content-snapshot`

## Scope

- `src/CryBits.Content/Catalogs/ContentSnapshot.cs`
- `src/CryBits.Content/Catalogs/ContentSchemaVersion.cs`
- `tests/CryBits.Content.Tests/Catalogs/ContentSnapshotTests.cs`

W2-A and W2-B must be merged first. Do not edit the solution, props, packages,
docs, or other projects.

## API

```csharp
public readonly record struct ContentSchemaVersion(int Value)
{
    public static readonly ContentSchemaVersion Current = new(1);
}

public sealed class ContentSnapshot
{
    public ContentRevision Revision { get; }
    public ContentSchemaVersion SchemaVersion { get; }
    public DefinitionSet Definitions { get; }
    public MapCatalog Maps { get; }
    public AssetCatalog Assets { get; }
    public GameRules Rules { get; }
    public LocalizationSet Localization { get; }

    public static ContentSnapshot Empty { get; }

    public ContentSnapshot(
        ContentRevision revision,
        ContentSchemaVersion schemaVersion,
        DefinitionSet definitions,
        MapCatalog maps,
        AssetCatalog assets,
        GameRules rules,
        LocalizationSet localization);

    public ContentSnapshot WithRevision(ContentRevision revision);
}
```

Rules:

- All properties are immutable and non-null.
- The constructor rejects `SchemaVersion` <= 0.
- `Empty` uses `ContentRevision.Empty`, `ContentSchemaVersion.Current`,
  `DefinitionSet.Empty`, an empty map catalog, an empty asset catalog,
  `GameRules.Default`, and an empty localization set.
- No lazy loading, no file I/O, no serialization, no mutable caches.
- Lookup methods are O(1) and delegate to the catalogs.
- `WithRevision` returns a new snapshot sharing the same catalogs; used by tests
  and the content agent when only identity changes.

## Tests

- Construction preserves every catalog reference.
- Null arguments throw.
- Invalid schema version throws.
- `Empty` is usable and has the expected empty counts.
- `WithRevision` changes only the revision and preserves all other references.
- Lookups through the snapshot match the underlying catalogs.

## Acceptance

```bash
dotnet build src/CryBits.Content/CryBits.Content.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commit

`feat(content): add immutable content snapshot` — body references `Refs: W2-C`.
