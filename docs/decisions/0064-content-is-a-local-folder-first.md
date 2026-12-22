# ADR-064: Content is a local folder

**Status:** accepted · 2026-12-22, amended the same day

**Replaces:** ADR-052

A game is a folder of JSON, images and audio in Git. The editor opens that folder,
the content tool compiles it, the server runs the result, and clients receive content
from the server. The gRPC content service, its client and its store are deleted.

The engine ships as binaries. Game makers bring their own assets and keep their own
game folder. This repository keeps only a small demo with few assets, not a full game.

**Why.** The editor could not open anything without a running service and PostgreSQL.
A new user should get from template to a walking character without installing a
database.

**Consequences.** Git provides history, review and rollback. The immutable,
hash-addressed bundle stays: it is still what servers run and clients cache.
Several people editing at once use Git branches.
