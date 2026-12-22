# ADR-040a: Intra-tick movement order is advance-then-start

**Status:** superseded by [ADR-078](0078-characters-move-freely.md) · 2026-12-22

Within `Simulation`, `MovementSystem` first advances every in-flight step once,
then applies the commands accepted for that tick. A command accepted in tick T
therefore begins integrating in tick T+1 (tile traversal takes
`ceil(tileUnits / speed) + 1` ticks for a fresh step).

Client prediction and replay must mirror this order exactly — advance the
in-flight step, then start at most one new command — or client and server
positions diverge by one tick permanently. W8-A's `AdvanceTick` and
`PredictionQueue.Reconcile` are bound by this ADR; W4-G's implementation is the
reference.
