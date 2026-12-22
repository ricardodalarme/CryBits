# ADR-009: EF Core with provider parity

**Status:** accepted · 2026-10-23

Dedicated servers use PostgreSQL via Npgsql. Offline/embedded mode uses SQLite.
Both share the same EF Core model and migration strategy.

**Why:** migrations, optimistic concurrency, JSONB, and a mature operational
story. Two hand-written data layers would repeat the current divergence.
