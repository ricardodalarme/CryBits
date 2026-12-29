using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
using CryBits.Persistence.Transactions;
using CryBits.Server.Saving;

namespace CryBits.Server.Tests;

internal sealed class FakeAccountRepository : IAccountRepository
{
    // The real repository compares the version and writes in one statement, so the fake must too.
    private readonly Lock _gate = new();

    public Dictionary<Guid, AccountRecord> Accounts { get; } = [];

    public int UpdateCount { get; private set; }

    public bool ObservedTickThread { get; private set; }

    public Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
        string usernameNormalized,
        CancellationToken cancellationToken = default
    )
    {
        lock (_gate)
        {
            ObserveThread();
            var account = Accounts.Values.FirstOrDefault(candidate =>
                string.Equals(candidate.UsernameNormalized, usernameNormalized, StringComparison.Ordinal)
            );
            return Task.FromResult(
                account is null
                    ? Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
                    : Result<AccountRecord>.Ok(account)
            );
        }
    }

    public Task<Result<AccountRecord>> GetAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObserveThread();
            return Task.FromResult(
                Accounts.TryGetValue(accountId, out var account)
                    ? Result<AccountRecord>.Ok(account)
                    : Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
            );
        }
    }

    public Task<Result<AccountRecord>> CreateAsync(AccountRecord account, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObserveThread();
            if (
                Accounts.Values.Any(existing =>
                    string.Equals(existing.UsernameNormalized, account.UsernameNormalized, StringComparison.Ordinal)
                )
            )
            {
                return Task.FromResult(Result<AccountRecord>.Fail(PersistenceErrors.DuplicateError("duplicate")));
            }

            Accounts[account.Id] = account;
            return Task.FromResult(Result<AccountRecord>.Ok(account));
        }
    }

    public Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        long expectedVersion,
        CancellationToken cancellationToken = default
    )
    {
        lock (_gate)
        {
            ObserveThread();
            UpdateCount++;
            if (expectedVersion < 0 || account.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(
                        PersistenceErrors.InvalidStateError("The account version must equal the expected version.")
                    )
                );
            }

            if (!Accounts.TryGetValue(account.Id, out var stored))
            {
                return Task.FromResult(Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing")));
            }

            if (stored.Version != expectedVersion)
            {
                return Task.FromResult(Result<AccountRecord>.Fail(PersistenceErrors.ConflictError("stale")));
            }

            var updated = account with { Version = expectedVersion + 1 };
            Accounts[account.Id] = updated;
            return Task.FromResult(Result<AccountRecord>.Ok(updated));
        }
    }

    public Task<Result> DeleteAsync(Guid accountId, long expectedVersion, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObserveThread();
            if (!Accounts.TryGetValue(accountId, out var stored))
            {
                return Task.FromResult(Result.Fail(PersistenceErrors.NotFoundError("missing")));
            }

            if (stored.Version != expectedVersion)
            {
                return Task.FromResult(Result.Fail(PersistenceErrors.ConflictError("stale")));
            }

            Accounts.Remove(accountId);
            if (Characters is not null)
            {
                foreach (
                    var character in Characters
                        .Characters.Values.Where(candidate => candidate.AccountId == accountId)
                        .Select(static candidate => candidate.Id)
                        .ToArray()
                )
                {
                    Characters.Characters.Remove(character);
                }
            }

            return Task.FromResult(Result.Ok());
        }
    }

    public FakeCharacterRepository? Characters { get; set; }

    private void ObserveThread() => ObservedTickThread |= Thread.CurrentThread.Name == "simulation-tick";
}

internal sealed class FakeCharacterRepository : ICharacterRepository
{
    public Dictionary<Guid, CharacterRecord> Characters { get; } = [];

    public int UpdateCount { get; private set; }

    public bool ObservedTickThread { get; private set; }

    public Task<Result<CharacterRecord>> GetAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        ObserveThread();
        return Task.FromResult(
            Characters.TryGetValue(characterId, out var record)
                ? Result<CharacterRecord>.Ok(record)
                : Result<CharacterRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
        );
    }

    public Task<Result<ImmutableArray<CharacterRecord>>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    )
    {
        ObserveThread();
        var records = Characters
            .Values.Where(record => record.AccountId == accountId)
            .OrderBy(record => record.NameNormalized, StringComparer.Ordinal)
            .ToImmutableArray();
        return Task.FromResult(Result<ImmutableArray<CharacterRecord>>.Ok(records));
    }

    public Task<Result<CharacterRecord>> CreateAsync(
        CharacterRecord character,
        CancellationToken cancellationToken = default
    )
    {
        ObserveThread();
        if (
            Characters.Values.Any(record =>
                string.Equals(record.NameNormalized, character.NameNormalized, StringComparison.Ordinal)
            )
        )
        {
            return Task.FromResult(Result<CharacterRecord>.Fail(PersistenceErrors.DuplicateError("duplicate")));
        }

        Characters[character.Id] = character;
        return Task.FromResult(Result<CharacterRecord>.Ok(character));
    }

    public Task<Result<CharacterRecord>> UpdateAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken = default
    )
    {
        ObserveThread();
        UpdateCount++;
        if (!Characters.TryGetValue(record.Id, out var stored))
        {
            return Task.FromResult(Result<CharacterRecord>.Fail(PersistenceErrors.NotFoundError("missing")));
        }

        if (stored.Version != expectedVersion)
        {
            return Task.FromResult(Result<CharacterRecord>.Fail(PersistenceErrors.ConflictError("stale")));
        }

        var updated = record with { Version = expectedVersion + 1 };
        Characters[record.Id] = updated;
        return Task.FromResult(Result<CharacterRecord>.Ok(updated));
    }

    public Task<Result> DeleteAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        ObserveThread();
        return Task.FromResult(
            Characters.Remove(characterId) ? Result.Ok() : Result.Fail(PersistenceErrors.NotFoundError("missing"))
        );
    }

    private void ObserveThread() => ObservedTickThread |= Thread.CurrentThread.Name == "simulation-tick";
}

internal sealed class NoopUnitOfWork : IUnitOfWork
{
    public Task<Result<ITransaction>> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(Result.Ok());
}

internal sealed class FakePersistenceScope : IPersistenceScope
{
    public FakePersistenceScope(
        IAccountRepository accounts,
        ICharacterRepository characters,
        IBanRepository bans,
        IAdminAuditRepository adminAudit,
        IStaffRoleRepository? staffRoles = null
    )
    {
        Accounts = accounts;
        Characters = characters;
        Bans = bans;
        AdminAudit = adminAudit;
        StaffRoles = staffRoles ?? new FakeStaffRoleRepository();
    }

    public IAccountRepository Accounts { get; }

    public IStaffRoleRepository StaffRoles { get; }

    public ICharacterRepository Characters { get; }

    public IBanRepository Bans { get; }

    public IAdminAuditRepository AdminAudit { get; }

    public IItemHistoryRepository History { get; } = new FakeItemHistoryRepository();

    public IWorldVariableRepository WorldVariables { get; } = new FakeWorldVariableRepository();

    public IUnitOfWork UnitOfWork { get; } = new NoopUnitOfWork();

    public IBankRepository Banks { get; } = new FakeBankRepository();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeBankRepository : IBankRepository
{
    private readonly Dictionary<(string, Guid), BankRecord> _rows = [];

    public Task<IReadOnlyList<BankRecord>> ListAsync(
        IReadOnlyCollection<string> owners,
        CancellationToken cancellationToken = default
    ) => Task.FromResult<IReadOnlyList<BankRecord>>([.. _rows.Values.Where(row => owners.Contains(row.Owner))]);

    public Task SaveAsync(BankRecord record, CancellationToken cancellationToken = default)
    {
        _rows[(record.Owner, record.BankId)] = record;
        return Task.CompletedTask;
    }
}

internal sealed class FakeWorldVariableRepository : IWorldVariableRepository
{
    private readonly Dictionary<string, WorldVariableStateRecord> _rows = [with(StringComparer.Ordinal)];

    public Task<WorldVariableStateRecord?> GetAsync(string scopeKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(_rows.TryGetValue(scopeKey, out var record) ? record : null);

    public Task SaveAsync(
        string scopeKey,
        string stateJson,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default
    )
    {
        var version = _rows.TryGetValue(scopeKey, out var existing) ? existing.Version + 1 : 1;
        _rows[scopeKey] = new WorldVariableStateRecord(scopeKey, stateJson, version, updatedAt);
        return Task.CompletedTask;
    }
}

internal sealed class FakePersistenceStoreFactory : IPersistenceStoreFactory
{
    public FakePersistenceStoreFactory(
        IAccountRepository accounts,
        ICharacterRepository characters,
        IBanRepository? bans = null,
        IAdminAuditRepository? adminAudit = null,
        IStaffRoleRepository? staffRoles = null
    )
    {
        Accounts = accounts;
        Characters = characters;
        Bans = bans ?? new FakeBanRepository();
        AdminAudit = adminAudit ?? new FakeAdminAuditRepository();
        StaffRoles = staffRoles ?? new FakeStaffRoleRepository();
        if (accounts is FakeAccountRepository fakeAccounts)
        {
            fakeAccounts.Characters = characters as FakeCharacterRepository;
        }
    }

    public IAccountRepository Accounts { get; }

    public IStaffRoleRepository StaffRoles { get; }

    public ICharacterRepository Characters { get; }

    public IBanRepository Bans { get; }

    public IAdminAuditRepository AdminAudit { get; }

    public Task<IPersistenceScope> OpenScopeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IPersistenceScope>(
            new FakePersistenceScope(Accounts, Characters, Bans, AdminAudit, StaffRoles)
        );
}

internal sealed class FakeStaffRoleRepository : IStaffRoleRepository
{
    public Dictionary<Guid, StaffRoleAssignmentRecord> Assignments { get; } = [];

    public int GetCount { get; private set; }

    /// <summary>A failure GetAsync returns instead of reading the assignments, or <see langword="null"/>.</summary>
    public Error? GetFailure { get; set; }

    public Task<Result<StaffRoleAssignmentRecord>> GetAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    )
    {
        GetCount++;
        if (GetFailure is { } failure)
        {
            return Task.FromResult(Result<StaffRoleAssignmentRecord>.Fail(failure));
        }

        return Task.FromResult(
            Assignments.TryGetValue(accountId, out var assignment)
                ? Result<StaffRoleAssignmentRecord>.Ok(assignment)
                : Result<StaffRoleAssignmentRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
        );
    }

    public Task<Result<ImmutableArray<StaffRoleAssignmentRecord>>> ListAsync(
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<StaffRoleAssignmentRecord>>.Ok([
                .. Assignments.Values.OrderBy(assignment => assignment.AccountId),
            ])
        );

    public Task<Result<StaffRoleAssignmentRecord>> AssignAsync(
        StaffRoleAssignmentRecord assignment,
        CancellationToken cancellationToken = default
    )
    {
        Assignments[assignment.AccountId] = assignment;
        return Task.FromResult(Result<StaffRoleAssignmentRecord>.Ok(assignment));
    }

    public Task<Result> RevokeAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        Task.FromResult(
            Assignments.Remove(accountId) ? Result.Ok() : Result.Fail(PersistenceErrors.NotFoundError("missing"))
        );
}

internal sealed class FakeBanRepository : IBanRepository
{
    public List<BanRecord> Bans { get; } = [];

    /// <summary>Runs after each lookup, so a test can store a ban right after a check answered.</summary>
    public Action<BanKind>? AfterGet { get; set; }

    public Task<Result<BanRecord>> GetAsync(BanKind kind, string target, CancellationToken cancellationToken = default)
    {
        var found = Bans.FirstOrDefault(ban =>
            ban.Kind == kind && string.Equals(ban.Target, Normalize(kind, target), StringComparison.Ordinal)
        );
        AfterGet?.Invoke(kind);
        return Task.FromResult(
            found is null
                ? Result<BanRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
                : Result<BanRecord>.Ok(found)
        );
    }

    public Task<Result<BanRecord>> CreateAsync(BanRecord ban, CancellationToken cancellationToken = default)
    {
        if (
            Bans.Any(existing =>
                existing.Kind == ban.Kind
                && string.Equals(existing.Target, Normalize(ban.Kind, ban.Target), StringComparison.Ordinal)
            )
        )
        {
            return Task.FromResult(Result<BanRecord>.Fail(PersistenceErrors.DuplicateError("duplicate")));
        }

        Bans.Add(ban);
        return Task.FromResult(Result<BanRecord>.Ok(ban));
    }

    public Task<Result> DeleteAsync(BanKind kind, string target, CancellationToken cancellationToken = default)
    {
        var removed = Bans.RemoveAll(ban =>
            ban.Kind == kind && string.Equals(ban.Target, Normalize(kind, target), StringComparison.Ordinal)
        );
        return Task.FromResult(removed > 0 ? Result.Ok() : Result.Fail(PersistenceErrors.NotFoundError("missing")));
    }

    public Task<Result<ImmutableArray<BanRecord>>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(
            Result<ImmutableArray<BanRecord>>.Ok([
                .. Bans.OrderBy(ban => ban.Kind).ThenBy(ban => ban.Target, StringComparer.Ordinal),
            ])
        );

    private static string Normalize(BanKind kind, string target) =>
        kind == BanKind.Address ? target.Trim().ToLowerInvariant() : target.Trim();
}

internal sealed class FakeAdminAuditRepository : IAdminAuditRepository
{
    public List<AdminAuditRecord> Records { get; } = [];

    public Task<Result> RecordAsync(AdminAuditRecord record, CancellationToken cancellationToken = default)
    {
        Records.Add(record);
        return Task.FromResult(Result.Ok());
    }

    public Task<Result<ImmutableArray<AdminAuditRecord>>> ListRecentAsync(
        int limit,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<AdminAuditRecord>>.Ok([
                .. Records
                    .OrderByDescending(record => record.OccurredAt)
                    .ThenByDescending(record => record.Id)
                    .Take(Math.Max(limit, 0)),
            ])
        );
}

internal static class TestData
{
    public static readonly Guid AccountId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    public static readonly Guid CharacterId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    public static readonly ContentId<ClassDefinition> ClassId = new(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));
    public static readonly ContentRevision Revision = new(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));
    public static readonly ZoneId Zone = new(Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"));
    public static readonly MapId Map = new(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));

    public static CharacterRecord Character(string name = "Alice", Guid? accountId = null, Guid? characterId = null)
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(1);
        var state = new CharacterState(
            Zone,
            Map,
            new WorldPosition(4 * WorldUnits.PerTile, 5 * WorldUnits.PerTile),
            Direction.Down,
            ClassId,
            name,
            7,
            [new InventorySlotState(0, new ContentId<ItemDefinition>(Guid.CreateVersion7()), 3)],
            [new EquipmentSlotState(EquipmentSlot.Weapon, new ContentId<ItemDefinition>(Guid.CreateVersion7()))],
            42,
            now,
            [
                TestSections.VitalsSection(new VitalPools(80, 20, 100, 30)),
                TestSections.ProgressionSection(new ProgressionState(1234, 7, 2, 1, 2, 3, 4, 5)),
                new StoredModuleSection(
                    "rpg.hotbar",
                    1,
                    $$"""{"slots":[{"item":{"value":"{{Guid.CreateVersion7()}}"},"type":"Inventory"}]}"""
                ),
            ]
        );

        return new CharacterRecord(
            characterId ?? CharacterId,
            accountId ?? AccountId,
            name.ToUpperInvariant(),
            name,
            ClassId,
            state,
            Revision,
            3,
            now,
            now,
            now
        );
    }

    public static AccountRecord Account(
        string username = "alice",
        string passwordHash = "hash",
        string scheme = "argon2id",
        short status = 0,
        Guid? id = null,
        string? recoveryCodeHash = null,
        string? recoveryCodeScheme = null,
        string? passwordResetTokenHash = null,
        string? passwordResetTokenScheme = null,
        DateTimeOffset? passwordResetTokenExpiresAt = null
    )
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(1);
        return new AccountRecord(
            id ?? Guid.CreateVersion7(),
            username.ToUpperInvariant(),
            username,
            passwordHash,
            scheme,
            0,
            status,
            1,
            now,
            now,
            recoveryCodeHash,
            recoveryCodeScheme,
            passwordResetTokenHash,
            passwordResetTokenScheme,
            passwordResetTokenExpiresAt
        );
    }
}

internal sealed class FakeItemHistoryRepository : IItemHistoryRepository
{
    public List<ItemHistoryRecord> Records { get; } = [];

    public ImmutableArray<ItemHistoryRecord> Snapshot() =>
        [.. Records.OrderBy(row => row.Tick).ThenBy(row => row.OccurredAt).ThenBy(row => row.Id)];

    public Task<Result> AppendBatchAsync(
        ImmutableArray<ItemHistoryRecord> records,
        CancellationToken cancellationToken = default
    )
    {
        Records.AddRange(records);
        return Task.FromResult(Result.Ok());
    }

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByCharacterAsync(
        Guid characterId,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<ItemHistoryRecord>>.Ok([
                .. Snapshot()
                    .Where(row =>
                        row.CharacterId == characterId
                        && (from is null || row.OccurredAt >= from)
                        && (to is null || row.OccurredAt <= to)
                    ),
            ])
        );

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByTraceAsync(
        Guid traceId,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<ItemHistoryRecord>>.Ok([.. Snapshot().Where(row => row.TraceId == traceId)])
        );

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByItemAsync(
        Guid itemId,
        int limit = 200,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<ItemHistoryRecord>>.Ok([
                .. Snapshot().Where(row => row.ItemId == itemId).TakeLast(Math.Max(limit, 0)),
            ])
        );

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByReferenceAsync(
        long reference,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<ItemHistoryRecord>>.Ok([.. Snapshot().Where(row => row.Reference == reference)])
        );

    public Task<Result<ImmutableDictionary<(Guid CharacterId, Guid ItemId), Guid>>> GetLatestTracesAsync(
        CancellationToken cancellationToken = default
    )
    {
        var builder = ImmutableDictionary.CreateBuilder<(Guid CharacterId, Guid ItemId), Guid>();
        foreach (var row in Snapshot())
        {
            builder[(row.CharacterId, row.ItemId)] = row.TraceId;
        }

        return Task.FromResult(
            Result<ImmutableDictionary<(Guid CharacterId, Guid ItemId), Guid>>.Ok(builder.ToImmutable())
        );
    }

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListAllAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<ItemHistoryRecord>>.Ok([
                .. Snapshot()
                    .Where(row => (from is null || row.OccurredAt >= from) && (to is null || row.OccurredAt <= to)),
            ])
        );

    public Task<Result<int>> PruneBeforeAsync(
        DateTimeOffset cutoff,
        ItemHistoryKind? kind = null,
        CancellationToken cancellationToken = default
    )
    {
        var removed = Records.RemoveAll(row => row.OccurredAt < cutoff && (kind is null || row.Kind == kind));
        return Task.FromResult(Result<int>.Ok(removed));
    }
}
