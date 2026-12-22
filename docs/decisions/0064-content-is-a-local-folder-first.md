# ADR-064: Content is a local folder first

**Status:** accepted · 2026-12-22

**Replaces:** ADR-052 as the only way for a server to get content

A game is a folder of JSON, images and audio in Git. The editor opens that
folder, the dev server compiles it, and clients receive content from the server.
The gRPC content service becomes optional.

**Why.** Today the editor cannot open anything without a running service and
PostgreSQL. A new user should get from template to a walking character without
installing a database.

**Consequences.** Git provides history, review and rollback. The immutable,
hash-addressed bundle stays: it is still what servers run and clients cache.
Several people editing at once use Git branches until a team really needs a
shared service.
