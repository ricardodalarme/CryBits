# ADR-017: `TickDuration` is scheduler-facing and truncated

**Status:** accepted · 2026-10-23

`TickRate.TickDuration` truncates to whole `TimeSpan` ticks. The server tick
driver uses a monotonic deadline with integer tick counts, never an accumulated
`TickDuration`. Presentation may use the value for interpolation windows only.
