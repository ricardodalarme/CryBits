# ADR-033: One system graph per zone; instances stateless or per-zone

**Status:** accepted · 2026-10-23

A `SystemGraph` is validated against one `ComponentRegistry` and bound to that
world. `Execute` rejects a context from a different world. Systems must not
carry cross-zone mutable state; a stateful system (destination claims, AI
scratch) is instantiated per zone. The server's real `GlobalDomain` aggregate is
`WorldCoordinator` in W7-D, not a phase in a per-zone graph.
