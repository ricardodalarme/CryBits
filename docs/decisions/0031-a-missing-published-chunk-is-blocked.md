# ADR-031: A missing published chunk is blocked

**Status:** accepted · 2026-10-23

If a tile is inside a map's bounds but its chunk is not published, the tile is
treated as blocked. Empty chunks are omitted from bundles, so sparse maps have
`void` areas that are not walkable. Content validation must not require every
in-bounds tile to have a chunk; AI/pathing diagnostics should report
`StartBlocked`/`GoalBlocked` for voids.
