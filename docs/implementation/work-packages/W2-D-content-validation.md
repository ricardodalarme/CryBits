# W2-D — Content Validation

**Branch:** `feat/w2-d-content-validation` · **Worktree:** `.slim/worktrees/w2-d-content-validation`

## Scope

- `src/CryBits.Content/Validation/**`
- `tests/CryBits.Content.Tests/Validation/**`

W2-C must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## API

```csharp
public sealed class ValidationReport
{
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
    public bool HasErrors { get; }
    public int ErrorCount { get; }
    public int WarningCount { get; }
    public bool IsValid => !HasErrors;
}

public static class ContentValidator
{
    public static ValidationReport Validate(ContentSnapshot snapshot);
}
```

`Diagnostic` and `DiagnosticSeverity` come from `CryBits.Core.Diagnostics`.
Stable codes use the `content.<area>.<rule>` shape. Every diagnostic has a
severity, message, and source (definition ID, map ID, chunk coordinate, or
localization key).

## Rule groups

### Identity and schema

- Required fields present and non-empty.
- Stable IDs unique (catalogs already enforce this; re-check at the snapshot
  boundary).
- Enum values defined.
- Positive limits: max stack, respawn, prices, aggro range, movement speed.
- No `Guid.Empty` typed ID.

### References

- Class starting items resolve.
- Item required class resolves.
- NPC drops resolve and amounts are positive.
- NPC shop resolves.
- Shop items resolve and prices are non-negative.
- Map NPC placements resolve.
- Map warps resolve to an existing map and in-bounds tile.
- Tileset texture assets resolve.
- Map music/fog assets resolve.
- Every localization key referenced by a definition or map exists in the
  fallback locale.

### Spatial

- Map bounds have positive width/height.
- Every spawn, NPC placement, and warp source is inside bounds.
- Every chunk coordinate is inside the map's chunk bounds.
- Chunk coordinate uniqueness (catalog enforces).
- Spawn/warp destination tiles are not blocked in the chunk collision mask
  when that chunk is present.
- Tile attributes are inside the chunk's 32×32 range.

### Gameplay

- Class starting items fit the starting inventory/equipment rules.
- Item max stack >= 1; stackable items have max stack > 1.
- Loot chance is 0..1000 per mille; min amount <= max amount.
- Party share percent is 0..100.
- Experience growth and combat multipliers are positive.
- Shop buy/sell prices are non-negative and sell <= buy unless documented.

### Assets

- Referenced assets exist and have positive dimensions.
- Animation frames are inside the sheet bounds and have duration > 0.
- Atlas page is non-negative.

### Localization

- Every user-visible key exists in the fallback locale.
- No empty translations.
- Placeholder arity is consistent if placeholders are introduced later.

## Behavior

- Validation never throws for invalid content; it returns diagnostics.
- Validation does not mutate the snapshot.
- Validation is deterministic: same snapshot -> same ordered diagnostics.
- Diagnostics are ordered by severity (errors first), then code, then source.

## Tests

- A valid fixture snapshot returns `IsValid`.
- One test per diagnostic code, using a minimally invalid snapshot.
- Deterministic ordering with multiple diagnostics.
- Missing reference, out-of-bounds spawn, blocked spawn, bad loot range, missing
  localization key, and invalid asset frame.
- No exceptions for null/invalid data inside definitions.

## Acceptance

```bash
dotnet build src/CryBits.Content/CryBits.Content.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(content): add validation report and reference rules`
2. `feat(content): add spatial and gameplay validation`

Each body references `Refs: W2-D`.
