# ADR-038: PostgreSQL-backed tests are mandatory before persistence integration

**Status:** accepted · 2026-10-23

SQLite covers the shared model, but jsonb, timestamptz, advisory locks, SQLSTATE
23505 mapping, the filtered live-revision index, and savepoint recovery are
PostgreSQL-only. `CRYBITS_REQUIRE_POSTGRES=1 dotnet test CryBits.slnx` is mandatory before
W7-H and before release; the switch turns a missing-Docker skip into a failure.
