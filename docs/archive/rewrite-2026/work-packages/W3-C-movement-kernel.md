# W3-C — Deterministic Movement Kernel

**Branch:** `feat/w3-c-movement-kernel` · **Worktree:** `.slim/worktrees/w3-c-movement-kernel`

## Scope

Create `CryBits.Simulation.Movement` (references `Core`, `Content`,
`Simulation.Contracts`) and its tests:

- `src/CryBits.Simulation.Movement/Collision/**`
- `src/CryBits.Simulation.Movement/Steps/**`
- `tests/CryBits.Simulation.Tests/Movement/**`

Do not edit the solution, props, packages, docs, or other projects. The
orchestrator creates the project skeleton and solution entry.

## Collision abstraction

```csharp
public interface IMapCollision
{
    bool IsInBounds(MapId map, TilePosition tile);
    bool IsBlocked(MapId map, TilePosition tile);
    bool IsBlocked(MapId map, TilePosition tile, EntityHandle ignore);
    WarpTarget? GetWarp(MapId map, TilePosition tile);
}
```

- `MapCatalogCollision` adapts `MapCatalog` from `CryBits.Content`:
  static collision comes from chunk `CollisionMask` and `TileAttribute.Blocked`.
  Dynamic occupancy is supplied by a delegate or a second interface; the zone
  will implement that later.
- No ECS reference. No server reference. No allocation in `IsBlocked`.

## Movement kernel

Inputs are the component contracts `Position` and `Movement` plus
`GameRules.Movement`.

```csharp
public static class MovementKernel
{
    public static bool CanStep(IMapCollision map, MapId mapId,
        TilePosition from, Direction direction);

    public static MovementStartResult Start(in Position position,
        in Movement movement, Direction direction, MovementMode mode,
        IMapCollision map, in MovementRules rules);

    public static MovementStepResult Advance(in Position position,
        in Movement movement, in MovementRules rules);
}
```

Rules:

- Tiles are 1024 sub-tile units. Tile centers are `tile * 1024 + 512`.
- `Start` validates the actor is not already moving, the direction is cardinal,
  and the destination tile is in bounds and unblocked.
- `Start` sets `Movement.Target` to the adjacent tile center,
  `Destination` to the adjacent tile, `SpeedUnitsPerTick` from the rules
  (walk/run), `Moving = true`.
- `Advance` moves by `SpeedUnitsPerTick` toward `Target` on each axis. It snaps
  to the target when remaining distance is <= speed. It updates `Position.Tile`
  and `Facing` on arrival.
- `Advance` never overshoots. It is integer-only and frame-rate independent.
- `MovementStepResult` reports `Arrived`, `Warp` (if the destination tile has a
  warp), and the updated `Position`/`Movement`.
- A blocked destination leaves the state unchanged.
- Starting a move while moving is rejected unless the new direction is the same
  as the current direction (input buffering is a system concern).

## Tests

- Tile center math, including negative tile coordinates.
- Walk and run speeds; multiple ticks to cross a tile; exact arrival.
- Blocked destination, out-of-bounds, non-cardinal direction.
- Warp detection at arrival.
- No overshoot; no drift after many ticks.
- Same inputs produce byte-identical `Position`/`Movement` on repeated runs.
- 10,000-step randomized-but-seeded walk stays within bounds and never enters a
  blocked tile.

## Acceptance

```bash
dotnet build src/CryBits.Simulation.Movement/CryBits.Simulation.Movement.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(movement): add deterministic tile stepping`
2. `feat(movement): add content collision adapter`

Each body references `Refs: W3-C`.
