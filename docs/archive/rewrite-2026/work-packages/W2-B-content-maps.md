# W2-B — Map and Chunk Content Model

**Branch:** `feat/w2-b-content-maps` · **Worktree:** `.slim/worktrees/w2-b-content-maps`

## Scope

Map half of `CryBits.Content`:

- `src/CryBits.Content/Maps/**`
- `tests/CryBits.Content.Tests/Maps/**`

W2-A is created in parallel. Do not create or edit `Definitions`, `Assets`,
`Rules`, `Localization`, or `Catalogs`. If a shared type is missing (for example
`TileFlags`), define it in `Maps/` and report it; the orchestrator will reconcile
the namespace during integration. The project skeleton and solution entry are
created by the orchestrator.

## Model

- `TileFlags` is pre-existing in `CryBits.Content.Maps` and owned by the
  orchestrator. Do not recreate or edit it.
- `TileFlags.Animated` means the renderer resolves frames from the referenced
  asset's `AssetDescriptor.Frames`; there is no separate per-tile animation
  sequence in schema v1. W2-D validates that animated assets have frames.
- `TileLayer`: structure-of-arrays for a 32×32 chunk.
  - `ImmutableArray<ushort> AssetIndex`
  - `ImmutableArray<byte> SourceX`
  - `ImmutableArray<byte> SourceY`
  - `ImmutableArray<TileFlags> Flags`
  - `static TileLayer Empty`, `Length` (1024), indexer by local index/tile,
    `IsEmpty`, `Validate` (all arrays same length).
- `CollisionMask`: 1024-bit mask, 16 `ulong` words. Use `ImmutableArray<ulong>`
  or an inline array. `Empty`, `IsBlocked(int localX, int localY)`,
  `WithBlocked(int localX, int localY, bool blocked)`, `Count`,
  `WriteTo(Span<ulong>)`. Local coordinates 0..31; validate.
- `TileAttribute`: `bool Blocked`, `WarpTarget? Warp`, `SpawnPoint? Spawn`,
  `int Light`, `string? Trigger`.
- `WarpTarget(MapId Map, TilePosition Position, Direction Facing)`.
- `SpawnPoint(int Id, TilePosition Position, Direction Facing, SpawnKind Kind)`.
- `SpawnKind`: `Player`, `Npc`, `Event`.
- `NpcPlacement(ContentId<NpcDefinition> Npc, TilePosition Position, int RespawnSeconds)`.
  This references `NpcDefinition` from W2-A. `RespawnSeconds >= 0` overrides the
  definition's respawn; `-1` inherits it. W2-D validates the range.
- `WarpEdge(TilePosition From, WarpTarget Target)`.
- `MapEnvironment(AssetId? Music, int AmbientLight, WeatherKind Weather,
  AssetId? FogTexture)`; `WeatherKind`: `None`, `Rain`, `Snow`, `Fog`, `Storm`.
- `MapDefinition`:
  - `MapId Id`, `ZoneId Zone`, `LocalizationKey Name`, `TileRect Bounds`
  - `MapEnvironment Environment`
  - `ImmutableArray<AssetId> AssetPalette` — map-scoped palette; every
    `TileLayer.AssetIndex` is an index into this array. The palette is shared by
    all chunks and both layers. Max 65535 entries; W2-D validates every index.
  - `ChunkIndex Chunks`
  - `ImmutableArray<SpawnPoint> Spawns`
  - `ImmutableArray<NpcPlacement> Npcs`
  - `ImmutableArray<WarpEdge> Warps`
  - `int Revision`
- `ChunkEntry(ChunkCoord Coord, ContentHash Hash)`.
- `ChunkIndex`: immutable sorted array of `ChunkEntry`; `TryGet`,
  `Contains`, `All`, `Count`. No duplicate coords.
- `MapChunk`: `ChunkCoord Coord`, `int Revision`, `ContentHash Hash`,
  `TileLayer Ground`, `TileLayer Fringe`, `CollisionMask Collision`,
  `ImmutableDictionary<int, TileAttribute> Attributes`.
  - `GetAttribute(int localIndex)` / `TryGetAttribute`.
- `MapContent(MapDefinition Definition, ImmutableDictionary<ChunkCoord, MapChunk> Chunks)`
  with `GetChunk`, `TryGetChunk`, `Chunks`.
- `MapCatalog`: immutable lookup `MapId -> MapContent`; `Get`, `TryGet`, `All`
  (sorted by ID), `Count`, duplicate rejection.
- `TileGeometry` static helpers: `LocalIndex(int x, int y)`,
  `LocalX(int index)`, `LocalY(int index)`, `ChunkContains`, `GlobalTile`.

## Invariants

- Chunk coordinates are the only spatial key; no duplicated X/Y fields in both
  the chunk and its coordinate.
- Empty chunks are absent, not dense zero arrays.
- Attributes are sparse.
- All map/chunk data is immutable.
- Hash/revision are content metadata, not mutable state.
- Bounds are in tiles and must contain every spawn, NPC, warp source, and chunk.

## Tests

- Local index round-trips, including chunk edges.
- Collision mask set/clear/read at all four corners and out-of-range rejection.
- Layer validation rejects mismatched array lengths.
- Chunk index duplicate rejection and sorted iteration.
- Map catalog lookup/duplicates.
- Map bounds validation helper (if provided).
- Sparse attributes and absence semantics.

## Acceptance

```bash
dotnet build src/CryBits.Content/CryBits.Content.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(content): add layered map chunk model`
2. `feat(content): add collision and tile attributes`
3. `feat(content): add immutable map catalogs`

Each body references `Refs: W2-B`.
