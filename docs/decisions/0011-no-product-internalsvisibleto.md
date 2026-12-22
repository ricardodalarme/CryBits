# ADR-011: No product `InternalsVisibleTo`

**Status:** accepted · 2026-10-23

Composition roots may reference every layer. Libraries may not use
`InternalsVisibleTo` to reach across boundaries. Tests get internals through a
single test-only props file.

**Why:** the offline host diverged precisely because it was granted access to
server internals instead of composing the public graph.
