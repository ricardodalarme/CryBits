# ADR-023: SparseSet dense order is not canonical

**Status:** accepted · 2026-10-23

`SparseSet<T>` dense order is deterministic only for a given mutation history.
It is not canonical across save/load or storage reconstruction. Do not hash
dense order directly; iterate ascending entity indices or sort by `EntityKey`
for canonical state hashing.
