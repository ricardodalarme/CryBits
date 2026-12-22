# ADR-049: Runtime tie-breaks use handle index, never EntityKey order

**Status:** accepted · 2026-10-24

ADR-013 forbids `EntityKey` ordering as a deterministic tiebreaker: UUIDv7 bytes
are stable to compare but carry no gameplay meaning. Runtime selection among
equally-ranked entities (aggro, nearest target, focus) uses ascending
`EntityHandle.Index`, which is deterministic within a zone tick and requires no
extra state. Ties across zones or ticks are not compared.

Content-derived deterministic keys are still used for creation; they are never
the selection order.

W4-I's aggro tie-break follows this rule (it previously compared `EntityKey`).
