# W1-A — Core Identity, Math, and Time

**Branch:** `feat/w1-a-core-identity` · **Worktree:** `.slim/worktrees/w1-a-core-identity`

## Scope

Only these paths may change:

- `src/CryBits.Core/Ids/**`
- `src/CryBits.Core/Math/**`
- `src/CryBits.Core/Time/**`
- `tests/CryBits.Core.Tests/Ids/**`
- `tests/CryBits.Core.Tests/Math/**`
- `tests/CryBits.Core.Tests/Time/**`

Do **not** edit the solution, props, package files, other projects, docs, or
`src/legacy/**`. `EntityHandle` and `Tick` already exist; keep them and add
tests around them.

## Namespace convention

`CryBits.Core.Ids`, `CryBits.Core.Math`, `CryBits.Core.Time`.

## Required API

### IDs

All IDs are `readonly record struct` with a `Guid Value`, `Empty`, `IsEmpty`,
`New()` using `Guid.CreateVersion7()`, and `IComparable<T>`.

- `ContentId<T>` — phantom-typed content identity.
- `AssetId`
- `ContentRevision`
- `EntityKey`
- `ZoneId`
- `MapId`
- `WireEntityId(uint Value)` — session-scoped alias. `None = new(uint.MaxValue)`,
  `IsNone`. Must not use `0` as a sentinel.
- `EntityHandle` — already implemented. Add `IsAlive`-style helpers only if they
  do not require a world.

### Math

`WorldUnits`:

- `PerTile = 1024` (sub-tile units per tile)
- `TilesPerChunk = 32`
- `ChunkSize = PerTile * TilesPerChunk`

`TilePosition(int X, int Y)`:

- `Zero`, `Translate`, `+`, `-`, `ToWorld()`, `ToWorldCenter()`,
  `FromWorld(WorldPosition)`, `Deconstruct`, `ToString`.
- Negative coordinates must floor correctly.

`WorldPosition(int X, int Y)`:

- integer sub-tile coordinates
- `FromTile(TilePosition)`, `ToTile()` (floor), `Translate`
- `DistanceSquared(WorldPosition)` returning `long`
- `Lerp(a, b, numerator, denominator)` with integer rounding and denominator
  validation
- `ToTile()` must use floor division, not C# `/`.

`Direction` enum: `None = 0, Up = 1, Right = 2, Down = 3, Left = 4`.
Extension methods or instance methods: `Delta()` returning `TilePosition`,
`Opposite()`, `IsCardinal()`.

`TileRect(int X, int Y, int Width, int Height)`:

- `Zero`, `Right`, `Bottom`, `IsEmpty`
- `Contains(TilePosition)`, `Intersects(TileRect)`
- `FromChunks(ChunkCoord min, ChunkCoord max)`

`ChunkCoord(int X, int Y)`:

- `SizeInTiles = 32`, `SizeInWorldUnits`
- `FromTile(TilePosition)` using floor division
- `ToTileRect()`

`IntegerMath` static class:

- `FloorDiv(int value, int divisor)` for positive divisor, correct for negatives
- `CeilDiv(int value, int divisor)`
- `Clamp`, `Min`, `Max`
- `Sqrt(long value)` integer Newton method, throws for negative
- `MulDiv(int value, int multiplier, int divisor)` using `long`
- `IsPowerOfTwo(int)`

### Time

`Tick` — already implemented. Keep it.

`TickRate(int Hertz)`:

- validate `1..1000`
- `TicksPerSecond`, `TickDuration` (`TimeSpan`, scheduler/presentation only)
- `Add(Tick tick, long count)`
- `TicksFor(TimeSpan)` using integer math where practical

`TickContext` readonly record struct:

- `Tick Tick`
- `TickRate Rate`
- `ContentRevision ContentRevision`
- `ulong WorldSeed`

## Quality rules

- XML documentation on every public type and member.
- No external packages.
- No floating point in positions or ticks. `TickRate.TickDuration` may use
  `TimeSpan` because it is scheduler-facing.
- Use `readonly record struct` unless a mutable struct is required.
- Tests must cover negative coordinates, floor division, chunk boundaries,
  direction deltas, rect intersection edges, tick rate validation, and UUIDv7
  creation.

## Acceptance

```bash
dotnet build src/CryBits.Core/CryBits.Core.csproj -c Debug --nologo
dotnet test tests/CryBits.Core.Tests/CryBits.Core.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

All green. `git status --short` clean after commits.

## Commits

Use at most three commits:

1. `feat(core): add stable identity primitives`
2. `feat(core): add integer tile and world math`
3. `feat(core): add tick timing primitives`

Each body references `Refs: W1-A`.
