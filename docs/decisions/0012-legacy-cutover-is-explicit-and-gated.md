# ADR-012: Legacy cutover is explicit and gated

**Status:** accepted · 2026-10-23

The legacy projects are deleted only after the target engine passes the
parity matrix in `WORK-BREAKDOWN.md` (E10). Until then they remain the reference
for behavior and the only runnable product.

**Why:** deleting the reference before parity would make behavioral regressions
undetectable and remove the fallback.
