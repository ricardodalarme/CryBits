# ADR-015: `TickContext` carries `ContentRevision`, not `ContentSnapshot`

**Status:** accepted · 2026-10-23

`CryBits.Core` is layer 0 and cannot reference `CryBits.Content`. Therefore
`TickContext` carries `ContentRevision`; the zone runtime resolves the immutable
`ContentSnapshot` once per tick and passes it to systems through the zone
context. Do not append `ContentSnapshot` to `TickContext` later without moving
the type to a higher layer.
