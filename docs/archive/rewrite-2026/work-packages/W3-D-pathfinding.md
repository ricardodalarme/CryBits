# W3-D — Deterministic Pathfinding

**Branch:** `feat/w3-d-pathfinding` · **Worktree:** `.slim/worktrees/w3-d-pathfinding`

## Scope

- `src/CryBits.Simulation.Movement/Paths/**`
- `tests/CryBits.Simulation.Tests/Paths/**`

W3-C must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## API

```csharp
public enum PathFailureReason
{
    None, Unreachable, OutOfBounds, StartBlocked, GoalBlocked, NodeLimit
}

public readonly record struct PathResult(
    bool Success, PathFailureReason Reason, ImmutableArray<Direction> Steps);

public static class Pathfinder
{
    public static PathResult FindPath(IMapCollision map, MapId mapId,
        TilePosition start, TilePosition goal, int maxNodes = 4096);
}
```

Rules:

- Four-directional A*.
- Deterministic tie-breaking: lower `fScore`, then lower tile index
  (`y * width + x`), then insertion order. Never depend on hash iteration.
- Static collision from `IMapCollision`; dynamic occupancy through the same
  interface when the caller provides it.
- Do not return a path whose first step is illegal. If the goal is occupied,
  return `GoalBlocked` (no partial path).
- `maxNodes` bounds work; return `NodeLimit` when exceeded.
- No allocation per node beyond the open/closed sets and result array; reuse
  arrays where practical.
- The path is in traversal order and can be packed into `PathFollow`.

## Tests

- Straight line, L-shaped path, corridor, dead end, unreachable island.
- Obstacle avoidance where a greedy step would fail.
- Deterministic tie-break: two equal-cost paths always choose the same one.
- Negative tile coordinates.
- `GoalBlocked`, `StartBlocked`, `OutOfBounds`, `NodeLimit`.
- Path validation: every step is cardinal and every intermediate tile is
  walkable.
- Packed `PathFollow` round-trips the returned steps.

## Acceptance

```bash
dotnet build src/CryBits.Simulation.Movement/CryBits.Simulation.Movement.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(movement): add deterministic a-star pathfinding`

Body references `Refs: W3-D`.
