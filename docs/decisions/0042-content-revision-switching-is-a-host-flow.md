# ADR-042: Content revision switching is a host flow

**Status:** accepted · 2026-10-23

`ContentCache` is the in-memory content-addressed store primitive: verify on
ingress, LRU budget with the active revision pinned, staged atomic activation.
The revision-change flow (manifest diff, fetch changed assets by hash, file
store, flush on shutdown, offline store) is owned by W8-H with W2-I, not W8-A.
W8-H must wire `ContentRevisionChanged` and pin both revisions during a switch.
