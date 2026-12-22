# ADR-053: Trade registries are zone-scoped; parties are world-scoped

**Status:** accepted · 2026-10-24

Trade sessions store zone-local `EntityHandle`s, so a single world-wide trade
registry would evaluate another zone's handles against the wrong world. Each
zone owns one `TradeRegistry`; `TradeSystem` rejects a context from a different
zone, and sessions are keyed by `EntityKey`/`TradeId`, never addressed by handle
across zones. Cross-zone trading is not supported in v1 and is a later
coordinator concern.

Party membership stays world-scoped and key-based (`EntityKey`), because party
operations do not depend on zone-local handles.

Snapshot extraction carries `ZoneId`; its `EntityHandle` is diagnostic-only.
Trade sessions stamp a finished tick and are recycled deterministically after a
bounded retention, so the fixed session pool cannot leak.
