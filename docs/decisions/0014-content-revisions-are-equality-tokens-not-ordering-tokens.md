# ADR-014: Content revisions are equality tokens, not ordering tokens

**Status:** accepted · 2026-10-23

`ContentRevision` identifies a published bundle. Concurrent content agents and
rebuilds can produce UUID order that disagrees with publish order. Use revisions
for equality, staleness, and cache keys. The content service owns publish order,
parentage, and rollback history.
