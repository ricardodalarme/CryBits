# ADR-012: The legacy engine is deleted before parity

**Status:** accepted · 2026-10-23, amended 2026-12-22

The legacy engine is deleted now. The last tree that holds it is tagged
`legacy-final`. It is history, not a reference to copy from: missing features are
specified in [the roadmap](../roadmap.md) and built in the new engine.

This replaces the earlier rule that legacy stays until the parity matrix (E10) passes.

**Why.** It was not on the path to a playable game, nothing referenced it, and it
cost build time, package pins and guard rules.
