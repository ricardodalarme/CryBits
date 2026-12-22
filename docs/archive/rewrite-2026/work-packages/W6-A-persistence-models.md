# W6-A — Durable Models and Repository Contracts

**Branch:** `feat/w6-a-persistence-models` · **Worktree:** `.slim/worktrees/w6-a-persistence-models`

## Scope

- `src/CryBits.Persistence/Models/**`
- `src/CryBits.Persistence/Repositories/**`
- `src/CryBits.Persistence/Outbox/**`
- `src/CryBits.Persistence/Transactions/**`
- `tests/CryBits.Persistence.Tests/Models/**`
- `tests/CryBits.Persistence.Tests/Repositories/**`

W2-A must be merged first. Do not edit the solution, props, packages, docs, or
other projects. `CryBits.Persistence` references `Core` and `Content` only; no
EF Core types, no provider packages, no SQL.

## Principles

- The persistence layer owns durable records and repository contracts. It does
  not reference Simulation, Server, Protocol, or Net.
- Records are immutable; updates produce a new record with an incremented
  version.
- Expected failures (not found, conflict, duplicate) use `Result<T>` with stable
  error codes, not exceptions.
- No database call is designed to run on the tick thread.
- `CharacterState` is the durable document; the server maps simulation snapshots
  to it. Persistence does not reference Simulation.

## Identity and accounts

```csharp
public sealed record AccountRecord(
    Guid Id, string UsernameNormalized, string UsernameDisplay,
    string PasswordHash, string PasswordScheme, short Access, short Status,
    long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record CharacterRecord(
    Guid Id, Guid AccountId, string NameNormalized, string NameDisplay,
    ContentId<ClassDefinition> ClassId, CharacterState State,
    int StateSchemaVersion, ContentRevision ContentRevision,
    long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? LastSeenAt);
```

- `UsernameNormalized` and `NameNormalized` are unique indexes in the provider.
- `Version` is the optimistic concurrency token; updates require the expected
  version and produce `Version + 1`.
- `WithState` replaces the state and content revision but does not increment
  `Version`; the repository owns the increment and returns the updated record.
- `ContentRevision` records the content the state was written against.
- Row-level `ClassId` and `NameDisplay` must match `State.ClassId` and
  `State.DisplayName`. `PartyRecord` is authoritative for membership; the state
  `PartyId` is reconciled in the same unit of work.
- Normalized character names are globally unique (legacy behavior).

## Character state

```csharp
public sealed record CharacterState(
    int SchemaVersion,
    ZoneId Zone, MapId Map, TilePosition Tile, WorldPosition World,
    Direction Facing,
    ContentId<ClassDefinition> ClassId, string DisplayName,
    int Level, long Experience, int StatPoints, StatBlock AllocatedStats,
    Vitals Vitals,
    ImmutableArray<InventorySlotState> Inventory,
    ImmutableArray<EquipmentSlotState> Equipment,
    ImmutableArray<HotbarSlotState> Hotbar,
    Guid? PartyId, long PlayedTicks, DateTimeOffset LastSeenAt);
```

- `SchemaVersion` is the durable document version; migrations map old versions.
- Inventory/equipment/hotbar are fixed-size or bounded immutable arrays.
- No `string` fields other than display name; names are normalized at the
  account/character boundary.
- `CharacterState` is JSON-serializable by the provider later; no serialization
  attributes here. Validate `Zone`/`Map` are non-empty, level >= 1, experience/
  stat points/played ticks >= 0, current vitals within max, and `PartyId` only
  when the party exists.
- Enum JSON encoding is pinned by W6-B (names or stable numbers), never ambient
  ordering.

## Party and content revisions

```csharp
public sealed record PartyRecord(Guid Id, Guid LeaderCharacterId,
    DateTimeOffset CreatedAt, ImmutableArray<Guid> MemberCharacterIds,
    long Version)
{
    public PartyRecord TransferLeadership(Guid newLeader);
}
```

- Party membership is durable. Trade sessions are not.
- The provider enforces one party per character and one leader.
- `LeaderCharacterId` is validated against the member list even through `with`;
  the only supported leadership change is `TransferLeadership`, which requires
  the new leader to be a member.
- Member order is insertion order and must be persisted with an ordinal (or
  restored deterministically by `(JoinedAt, CharacterId)`).
- `ContentRevisionRecord(Guid Id, Guid? ParentId, string Status,
  ContentHash SchemaHash, ContentHash ManifestHash, string BundleUri,
  Guid CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset? PromotedAt)`.
  Statuses: `Draft`, `Validated`, `Published`, `Live`, `Archived`.

## Outbox

```csharp
public sealed record OutboxMessage(
    Guid Id, string Type, string PayloadJson, DateTimeOffset OccurredAt,
    DateTimeOffset? ProcessedAt, int Attempts, DateTimeOffset? NextAttemptAt,
    string? LastError, DateTimeOffset? DeadLetteredAt);
```

- Critical transactions (trade commit, item transfer, level-up) write an outbox
  message in the same transaction as the state change.
- Consumers are idempotent by message id.
- Retry/backoff and poison state are durable (`NextAttemptAt`, `LastError`,
  `DeadLetteredAt`); processing a processed message is `persistence.invalid_state`.
- Dequeue ties break by `OccurredAt` then `Id`.

## Repository contracts

Async, cancellation-aware, no EF types:

- `IAccountRepository`: `FindByNormalizedUsernameAsync`, `GetAsync`,
  `CreateAsync`, `UpdateAsync`.
- `ICharacterRepository`: `GetAsync`, `ListByAccountAsync`,
  `CreateAsync`, `UpdateAsync(CharacterRecord record, long expectedVersion)`,
  `DeleteAsync`.
- `IPartyRepository`: `GetByCharacterAsync`, `CreateAsync`, `AddMemberAsync`,
  `RemoveMemberAsync`, `DeleteAsync`.
- `IContentRevisionRepository`: `GetAsync`, `ListAsync`, `PromoteAsync`.
- `IOutboxRepository`: `EnqueueAsync`, `DequeueBatchAsync`,
  `MarkProcessedAsync`, `MarkFailedAsync`.
- `IUnitOfWork`: `SaveChangesAsync`, `BeginTransactionAsync`.
- `SaveChangesAsync` flushes but does not commit an open transaction. The unit
  of work and repositories share one provider scope/transaction. Nested
  transactions are unsupported and must be documented.
- Each repository interface documents its complete failure matrix, including
  `invalid_state` for bad batch/version/state and `duplicate` for id/name
  collisions.

Use `Result<T>` and stable error codes:

`persistence.not_found`, `persistence.conflict`, `persistence.duplicate`,
`persistence.unavailable`, `persistence.invalid_state`.

## Tests

- Record construction and version increment.
- Character state round-trip through a pure in-memory fake repository.
- Optimistic conflict: stale version returns `persistence.conflict` and does not
  overwrite.
- Duplicate username/name returns `persistence.duplicate`.
- Party invariants: one party per character, one leader, unique members.
- Outbox enqueue/dequeue/mark/attempts.
- `Result<T>` failure semantics.
- No EF/database types referenced by the persistence assembly (code inspection).
- State schema version is preserved; a future migration can distinguish v1.

## Acceptance

```bash
dotnet build src/CryBits.Persistence/CryBits.Persistence.csproj -c Debug --nologo
dotnet test tests/CryBits.Persistence.Tests/CryBits.Persistence.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(persistence): add durable account and character models`
2. `feat(persistence): add party content and outbox models`
3. `feat(persistence): add repository and unit-of-work contracts`

Each body references `Refs: W6-A`.
