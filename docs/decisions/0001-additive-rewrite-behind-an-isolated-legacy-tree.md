# ADR-001: Additive rewrite behind an isolated legacy tree

**Status:** accepted · 2026-10-23

> The legacy tree was deleted on 2026-12-22 ([ADR-012](0012-legacy-cutover-is-explicit-and-gated.md)).

The target engine is built additively under the canonical `CryBits.*` project
names. The pre-rewrite engine moved to `src/legacy/` with `CryBits.Legacy.*`
assembly names and remains buildable until parity.

**Why:** a big-bang rewrite would make `main` unbuildable for weeks and destroy
the ability to run parallel lanes. Legacy isolation frees the canonical names,
keeps a working reference implementation, and gives the cutover an explicit,
testable boundary.
