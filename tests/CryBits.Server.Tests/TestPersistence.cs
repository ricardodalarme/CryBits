using System.Collections.Immutable;
using CryBits.Core.History;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using CryBits.Persistence.Transactions;
using CryBits.Server.Persistence;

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
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObserveThread();
            var account = Accounts.Values.FirstOrDefault(
                candidate => string.Equals(candidate.UsernameNormalized, usernameNormalized, StringComparison.Ordinal));
            return Task.FromResult(
                account is null
                    ? Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
                    : Result<AccountRecord>.Ok(account));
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
                    : Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing")));
        }
    }

    public Task<Result<AccountRecord>> CreateAsync(AccountRecord account, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObserveThread();
            if (Accounts.Values.Any(
                    existing => string.Equals(
                        existing.UsernameNormalized,
                        account.UsernameNormalized,
                        StringComparison.Ordinal)))
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(PersistenceErrors.DuplicateError("duplicate")));
            }

            Accounts[account.Id] = account;
            return Task.FromResult(Result<AccountRecord>.Ok(account));
        }
    }

    public Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObserveThread();
            UpdateCount++;
            if (expectedVersion < 0 || account.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(
                        PersistenceErrors.InvalidStateError("The account version must equal the expected version.")));
            }

            if (!Accounts.TryGetValue(account.Id, out var stored))
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing")));
            }

            if (stored.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result<AccountRecord>.Fail(PersistenceErrors.ConflictError("stale")));
            }

            var updated = account with { Version = expectedVersion + 1 };
            Accounts[account.Id] = updated;
            return Task.FromResult(Result<AccountRecord>.Ok(updated));
        }
    }

    public Task<Result> DeleteAsync(
        Guid accountId,
        long expectedVersion,
        CancellationToken cancellationToken = default)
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
                foreach (var character in Characters.Characters.Values
                             .Where(candidate => candidate.AccountId == accountId)
                             .Select(static candidate => candidate.Id)
                             .ToArray())
                {
                    Characters.Characters.Remove(character);
                }
            }

            return Task.FromResult(Result.Ok());
        }
    }

    public FakeCharacterRepository? Characters { get; set; }

    private void ObserveThread() =>
        ObservedTickThread |= Thread.CurrentThread.Name == "simulation-tick";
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
                : Result<CharacterRecord>.Fail(PersistenceErrors.NotFoundError("missing")));
    }

    public Task<Result<ImmutableArray<CharacterRecord>>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        ObserveThread();
        var records = Characters.Values
            .Where(record => record.AccountId == accountId)
            .OrderBy(record => record.NameNormalized, StringComparer.Ordinal)
            .ToImmutableArray();
        return Task.FromResult(Result<ImmutableArray<CharacterRecord>>.Ok(records));
    }

    public Task<Result<CharacterRecord>> CreateAsync(
        CharacterRecord character,
        CancellationToken cancellationToken = default)
    {
        ObserveThread();
        if (Characters.Values.Any(
                record => string.Equals(record.NameNormalized, character.NameNormalized, StringComparison.Ordinal)))
        {
            return Task.FromResult(
                Result<CharacterRecord>.Fail(PersistenceErrors.DuplicateError("duplicate")));
        }

        Characters[character.Id] = character;
        return Task.FromResult(Result<CharacterRecord>.Ok(character));
    }

    public Task<Result<CharacterRecord>> UpdateAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        ObserveThread();
        UpdateCount++;
        if (!Characters.TryGetValue(record.Id, out var stored))
        {
            return Task.FromResult(
                Result<CharacterRecord>.Fail(PersistenceErrors.NotFoundError("missing")));
        }

        if (stored.Version != expectedVersion)
        {
            return Task.FromResult(
                Result<CharacterRecord>.Fail(PersistenceErrors.ConflictError("stale")));
        }

        var updated = record with { Version = expectedVersion + 1 };
        Characters[record.Id] = updated;
        return Task.FromResult(Result<CharacterRecord>.Ok(updated));
    }

    public Task<Result> DeleteAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        ObserveThread();
        return Task.FromResult(
            Characters.Remove(characterId)
                ? Result.Ok()
                : Result.Fail(PersistenceErrors.NotFoundError("missing")));
    }

    private void ObserveThread() =>
        ObservedTickThread |= Thread.CurrentThread.Name == "simulation-tick";
}

internal sealed class FakePartyRepository : IPartyRepository
{
    public PartyRecord? Party { get; set; }

    public List<Guid> Removed { get; } = [];

    public Task<Result<PartyRecord>> GetByCharacterAsync(
        Guid characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            Party is not null && Party.IsMember(characterId)
                ? Result<PartyRecord>.Ok(Party)
                : Result<PartyRecord>.Fail(PersistenceErrors.NotFoundError("missing")));

    public Task<Result<PartyRecord>> CreateAsync(PartyRecord party, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<PartyRecord>.Ok(party));

    public Task<Result<PartyRecord>> AddMemberAsync(
        Guid partyId,
        Guid characterId,
        long expectedVersion,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Result<PartyRecord>> RemoveMemberAsync(
        Guid partyId,
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        Removed.Add(characterId);
        return Task.FromResult(Result<PartyRecord>.Ok(Party!));
    }

    public Task<Result> DeleteAsync(Guid partyId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Ok());
}

internal sealed class NoopUnitOfWork : IUnitOfWork
{
    public Task<Result<ITransaction>> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Ok());
}

internal sealed class FakePersistenceScope : IPersistenceScope
{
    public FakePersistenceScope(
        IAccountRepository accounts,
        ICharacterRepository characters,
        IPartyRepository parties,
        IBanRepository bans,
        IAdminAuditRepository adminAudit)
    {
        Accounts = accounts;
        Characters = characters;
        Parties = parties;
        Bans = bans;
        AdminAudit = adminAudit;
    }

    public IAccountRepository Accounts { get; }

    public ICharacterRepository Characters { get; }

    public IPartyRepository Parties { get; }

    public IBanRepository Bans { get; }

    public IAdminAuditRepository AdminAudit { get; }

    public IItemHistoryRepository History { get; } = new FakeItemHistoryRepository();

    public IWorldVariableRepository WorldVariables { get; } = new FakeWorldVariableRepository();

    public IUnitOfWork UnitOfWork { get; } = new NoopUnitOfWork();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeWorldVariableRepository : IWorldVariableRepository
{
    private readonly Dictionary<string, WorldVariableStateRecord> _rows = new(StringComparer.Ordinal);

    public Task<WorldVariableStateRecord?> GetAsync(string scopeKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(_rows.TryGetValue(scopeKey, out var record) ? record : null);

    public Task SaveAsync(string scopeKey, string stateJson, DateTimeOffset updatedAt, CancellationToken cancellationToken = default)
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
        IPartyRepository parties,
        IBanRepository? bans = null,
        IAdminAuditRepository? adminAudit = null)
    {
        Accounts = accounts;
        Characters = characters;
        Parties = parties;
        Bans = bans ?? new FakeBanRepository();
        AdminAudit = adminAudit ?? new FakeAdminAuditRepository();
        if (accounts is FakeAccountRepository fakeAccounts)
        {
            fakeAccounts.Characters = characters as FakeCharacterRepository;
        }
    }

    public IAccountRepository Accounts { get; }

    public ICharacterRepository Characters { get; }

    public IPartyRepository Parties { get; }

    public IBanRepository Bans { get; }

    public IAdminAuditRepository AdminAudit { get; }

    public Task<IPersistenceScope> OpenScopeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IPersistenceScope>(new FakePersistenceScope(Accounts, Characters, Parties, Bans, AdminAudit));
}

internal sealed class FakeBanRepository : IBanRepository
{
    public List<BanRecord> Bans { get; } = [];

    /// <summary>Runs after each lookup, so a test can store a ban right after a check answered.</summary>
    public Action<BanKind>? AfterGet { get; set; }

    public Task<CryBits.Core.Results.Result<BanRecord>> GetAsync(
        BanKind kind,
        string target,
        CancellationToken cancellationToken = default)
    {
        var found = Bans.FirstOrDefault(
            ban => ban.Kind == kind && string.Equals(ban.Target, Normalize(kind, target), StringComparison.Ordinal));
        AfterGet?.Invoke(kind);
        return Task.FromResult(
            found is null
                ? CryBits.Core.Results.Result<BanRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
                : CryBits.Core.Results.Result<BanRecord>.Ok(found));
    }

    public Task<CryBits.Core.Results.Result<BanRecord>> CreateAsync(
        BanRecord ban,
        CancellationToken cancellationToken = default)
    {
        if (Bans.Any(
                existing => existing.Kind == ban.Kind
                    && string.Equals(existing.Target, Normalize(ban.Kind, ban.Target), StringComparison.Ordinal)))
        {
            return Task.FromResult(
                CryBits.Core.Results.Result<BanRecord>.Fail(PersistenceErrors.DuplicateError("duplicate")));
        }

        Bans.Add(ban);
        return Task.FromResult(CryBits.Core.Results.Result<BanRecord>.Ok(ban));
    }

    public Task<CryBits.Core.Results.Result> DeleteAsync(
        BanKind kind,
        string target,
        CancellationToken cancellationToken = default)
    {
        var removed = Bans.RemoveAll(
            ban => ban.Kind == kind
                && string.Equals(ban.Target, Normalize(kind, target), StringComparison.Ordinal));
        return Task.FromResult(
            removed > 0
                ? CryBits.Core.Results.Result.Ok()
                : CryBits.Core.Results.Result.Fail(PersistenceErrors.NotFoundError("missing")));
    }

    public Task<CryBits.Core.Results.Result<System.Collections.Immutable.ImmutableArray<BanRecord>>> ListAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            CryBits.Core.Results.Result<System.Collections.Immutable.ImmutableArray<BanRecord>>.Ok(
                [.. Bans.OrderBy(ban => ban.Kind).ThenBy(ban => ban.Target, StringComparer.Ordinal)]));

    private static string Normalize(BanKind kind, string target) =>
        kind == BanKind.Address ? target.Trim().ToLowerInvariant() : target.Trim();
}

internal sealed class FakeAdminAuditRepository : IAdminAuditRepository
{
    public List<AdminAuditRecord> Records { get; } = [];

    public Task<CryBits.Core.Results.Result> RecordAsync(
        AdminAuditRecord record,
        CancellationToken cancellationToken = default)
    {
        Records.Add(record);
        return Task.FromResult(CryBits.Core.Results.Result.Ok());
    }

    public Task<CryBits.Core.Results.Result<System.Collections.Immutable.ImmutableArray<AdminAuditRecord>>> ListRecentAsync(
        int limit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            CryBits.Core.Results.Result<System.Collections.Immutable.ImmutableArray<AdminAuditRecord>>.Ok(
                [.. Records.OrderByDescending(record => record.OccurredAt).ThenByDescending(record => record.Id).Take(Math.Max(limit, 0))]));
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
            CharacterState.CurrentSchemaVersion,
            Zone,
            Map,
            new TilePosition(4, 5),
            new WorldPosition(4 * WorldUnits.PerTile, 5 * WorldUnits.PerTile),
            Direction.Down,
            ClassId,
            name,
            7,
            1234,
            2,
            new StatBlock(1, 2, 3, 4, 5),
            new Vitals(80, 20, 100, 30),
            ImmutableArray.Create(new InventorySlotState(0, new ContentId<ItemDefinition>(Guid.CreateVersion7()), 3)),
            ImmutableArray.Create(new EquipmentSlotState(EquipmentSlot.Weapon, new ContentId<ItemDefinition>(Guid.CreateVersion7()))),
            ImmutableArray.Create(new HotbarSlotState(0, new ContentId<ItemDefinition>(Guid.CreateVersion7()))),
            ImmutableArray<QuestSlotState>.Empty,
            null,
            42,
            now);

        return new CharacterRecord(
            characterId ?? CharacterId,
            accountId ?? AccountId,
            name.ToUpperInvariant(),
            name,
            ClassId,
            state,
            CharacterState.CurrentSchemaVersion,
            Revision,
            3,
            now,
            now,
            now);
    }

    public static AccountRecord Account(
        string username = "alice",
        string passwordHash = "hash",
        string scheme = "argon2id",
        short status = 0,
        Guid? id = null,
        string? recoveryCodeHash = null,
        string? recoveryCodeScheme = null,
        string? email = null,
        string? passwordResetTokenHash = null,
        string? passwordResetTokenScheme = null,
        DateTimeOffset? passwordResetTokenExpiresAt = null)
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
            email,
            passwordResetTokenHash,
            passwordResetTokenScheme,
            passwordResetTokenExpiresAt);
    }

    public static PartyRecord Party(Guid leader, params Guid[] members)
    {
        var all = new[] { leader }.Concat(members).Distinct().ToArray();
        return new PartyRecord(Guid.CreateVersion7(), leader, DateTimeOffset.UnixEpoch, [.. all], 1);
    }
}


internal sealed class FakeItemHistoryRepository : IItemHistoryRepository
{
    public List<ItemHistoryRecord> Records { get; } = [];

    public ImmutableArray<ItemHistoryRecord> Snapshot() => [.. Records.OrderBy(row => row.Tick).ThenBy(row => row.OccurredAt).ThenBy(row => row.Id)];

    public Task<Result> AppendBatchAsync(
        ImmutableArray<ItemHistoryRecord> records,
        CancellationToken cancellationToken = default)
    {
        Records.AddRange(records);
        return Task.FromResult(Result.Ok());
    }

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByCharacterAsync(
        Guid characterId,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ImmutableArray<ItemHistoryRecord>>.Ok(
            [.. Snapshot().Where(row => row.CharacterId == characterId
                && (from is null || row.OccurredAt >= from)
                && (to is null || row.OccurredAt <= to))]));

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByTraceAsync(
        Guid traceId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ImmutableArray<ItemHistoryRecord>>.Ok(
            [.. Snapshot().Where(row => row.TraceId == traceId)]));

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByItemAsync(
        Guid itemId,
        int limit = 200,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ImmutableArray<ItemHistoryRecord>>.Ok(
            [.. Snapshot().Where(row => row.ItemId == itemId).TakeLast(Math.Max(limit, 0))]));

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListByReferenceAsync(
        long reference,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ImmutableArray<ItemHistoryRecord>>.Ok(
            [.. Snapshot().Where(row => row.Reference == reference)]));

    public Task<Result<ImmutableArray<ItemHistoryRecord>>> ListAllAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<ImmutableArray<ItemHistoryRecord>>.Ok(
            [.. Snapshot().Where(row => (from is null || row.OccurredAt >= from)
                && (to is null || row.OccurredAt <= to))]));

    public Task<Result<int>> PruneBeforeAsync(
        DateTimeOffset cutoff,
        ItemHistoryKind? kind = null,
        CancellationToken cancellationToken = default)
    {
        var removed = Records.RemoveAll(row => row.OccurredAt < cutoff && (kind is null || row.Kind == kind));
        return Task.FromResult(Result<int>.Ok(removed));
    }
}
