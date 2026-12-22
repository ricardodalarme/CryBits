# ADR-018: Integer rounding conventions are explicit

**Status:** accepted · 2026-10-23

- `IntegerMath.FloorDiv` / `CeilDiv` round toward negative/positive infinity.
- `IntegerMath.MulDiv` truncates toward zero.
- `WorldPosition.Lerp` rounds the scaled delta half away from zero, so ties
  resolve toward `to`.
- Movement and unit conversion must choose the named helper that matches the
  desired rule; do not use bare `/` when the sign is unknown.
- Later math packages may add `MulDivFloor` and `MulDivRound`; adding them is
  non-breaking.

## Review log

| Package | Reviewer | Verdict | Notes |
|---|---|---|---|
| W1-A | `@oracle` | PASS WITH WARNINGS | No blockers. Hardening pass queued for rect-edge overflow, invariant `ToString`, ID creation docs, `TickContext` validation, and edge-case tests. |
