# W6-B — EF Core Persistence, Migrations, and Workers

**Branch:** `feat/w6-b-efcore-persistence` · **Worktree:** `.slim/worktrees/w6-b-efcore-persistence`

## Scope

Create `CryBits.Persistence.EntityFrameworkCore` (references `Core`, `Content`,
`Persistence`) and `tests/CryBits.Persistence.Tests/EfCore/**`.

W6-A must be merged first. The orchestrator creates the project skeleton,
central packages, and solution entry before the lane starts. Do not edit the
solution, props, packages, docs, or other projects.

## Packages

Central versions:

- `Microsoft.EntityFrameworkCore` 10.0.13
- `Microsoft.EntityFrameworkCore.Sqlite` 10.0.13
- `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3
- `Microsoft.EntityFrameworkCore.Design` (private assets, provider project)
- `Testcontainers.PostgreSql` (test project, latest stable)

## Contexts

- `CryBitsDbContext` (abstract base) with `DbSet<AccountEntity>`,
  `CharacterEntity`, `PartyEntity`, `PartyMemberEntity`,
  `ContentRevisionEntity`, `OutboxMessageEntity`.
- `PostgresCryBitsDbContext` and `SqliteCryBitsDbContext` derive from it.
- Provider-specific migrations live in separate folders/assemblies:
  `Migrations/Postgres/**`, `Migrations/Sqlite/**`.
- Use `IDesignTimeDbContextFactory<T>` for both providers.

## Mapping

- Accounts: unique normalized username, access/status, timestamps.
- Characters: **globally** unique normalized name, `ClassId` (uuid),
  `StateJson` (JSONB on Postgres, TEXT JSON on SQLite), state schema version,
  content revision, `Version` concurrency token, timestamps.
- Parties: leader FK, members unique per character.
- Content revisions: parent FK, status, schema/manifest hashes, bundle URI,
  audit fields.
- Outbox: type, payload JSON, occurred/processed, attempts.
- JSON conversion uses a source-generated `JsonSerializerContext` for
  `CharacterState`; no reflection serializer at runtime. Pin enum encoding
  explicitly and keep versioned `CharacterStateV1` DTOs for migrations.
- Use `DateTimeOffset` with `timestamptz` on Postgres; store UTC.

## Migrations

- Checked-in migrations for both providers.
- Startup applies migrations only when explicitly configured (dev/CLI);
  production uses a migration command.
- PostgreSQL migration uses an advisory lock so only one migrator runs.
- Verify the database schema version and content schema version at startup;
  mismatch fails fast with a clear error.
- No `CheckExistence`-only schema creation.

## Repositories and unit of work

- Implement every W6-A repository interface.
- `AsNoTracking` for reads; tracked updates for writes.
- `UpdateAsync(record, expectedVersion)` uses a `WHERE id AND version = expected`
  update and returns `persistence.conflict` when zero rows change.
- Unique violations map to `persistence.duplicate` (provider-specific SQLSTATE
  for Postgres, `SqliteException` code for SQLite).
- `IUnitOfWork.SaveChangesAsync` wraps the provider transaction.
- No EF types leak outside this project.

## Workers

### Character persistence worker

- Bounded `Channel<CharacterSnapshotWorkItem>` with priority:
  disconnect/shutdown > dirty > periodic.
- One in-flight save per character; debounce dirty snapshots (default 5s).
- Optimistic concurrency; on conflict reload and merge only safe fields
  (last seen, played time) or return a degraded result.
- Never blocks the tick thread; the server enqueues immutable snapshots.
- Shutdown drains and flushes with a timeout.

### Outbox worker

- Poll/dequeue batches from the outbox table.
- Process idempotently by message id; mark processed or increment attempts.
- Retry with a bounded policy; poison messages are recorded, not dropped.
- Critical trade commits write the outbox row in the same transaction as the
  inventory transfer.

## Tests

- Testcontainers PostgreSQL and temporary SQLite file.
- Migrations apply from empty and are idempotent.
- Unique username/name/party constraints map to `persistence.duplicate`.
- Optimistic concurrency: two writers, one wins, one gets
  `persistence.conflict`; no lost update.
- `CharacterState` JSON round-trip including inventory/equipment/hotbar and
  content revision.
- Party membership invariants.
- Outbox enqueue/process/retry/poison.
- Character worker debounce and shutdown flush.
- Crash recovery: latest committed snapshot is read after restart.
- No database call on a simulation tick (server integration test later, W7-H).
- No EF types in `CryBits.Persistence` (architecture test).

## Acceptance

```bash
dotnet build src/CryBits.Persistence.EntityFrameworkCore/CryBits.Persistence.EntityFrameworkCore.csproj -c Debug --nologo
dotnet test tests/CryBits.Persistence.Tests/CryBits.Persistence.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

PostgreSQL tests require Docker; if unavailable, skip with an explicit
`Skip` reason and keep SQLite tests mandatory.

## Commits

1. `feat(persistence): add ef core model and provider contexts`
2. `feat(persistence): add migrations and repository implementations`
3. `feat(persistence): add character and outbox workers`
4. `test(persistence): add provider and durability coverage`

Each body references `Refs: W6-B`.

## Mandatory PostgreSQL gate

Before W7-H (and before any release), run the suite with a Docker host and:

```bash
CRYBITS_REQUIRE_POSTGRES=1 ./eng/gates.sh
```

The opt-in switch turns a missing-Docker skip into a failure. The unverified
surface is jsonb, timestamptz, advisory lock, SQLSTATE 23505 duplicate mapping,
the filtered Live index, and savepoint recovery inside an ambient transaction.
