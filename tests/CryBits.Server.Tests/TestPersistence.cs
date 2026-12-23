using System.Collections.Immutable;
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
    public Dictionary<Guid, AccountRecord> Accounts { get; } = [];

    public int UpdateCount { get; private set; }

    public bool ObservedTickThread { get; private set; }

    public Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
        string usernameNormalized,
        CancellationToken cancellationToken = default)
    {
        ObserveThread();
        var account = Accounts.Values.FirstOrDefault(
            candidate => string.Equals(candidate.UsernameNormalized, usernameNormalized, StringComparison.Ordinal));
        return Task.FromResult(
            account is null
                ? Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing"))
                : Result<AccountRecord>.Ok(account));
    }

    public Task<Result<AccountRecord>> GetAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        ObserveThread();
        return Task.FromResult(
            Accounts.TryGetValue(accountId, out var account)
                ? Result<AccountRecord>.Ok(account)
                : Result<AccountRecord>.Fail(PersistenceErrors.NotFoundError("missing")));
    }

    public Task<Result<AccountRecord>> CreateAsync(AccountRecord account, CancellationToken cancellationToken = default)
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

    public Task<Result<AccountRecord>> UpdateAsync(
        AccountRecord account,
        long expectedVersion,
        CancellationToken cancellationToken = default)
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

    public Task<Result> DeleteAsync(
        Guid accountId,
        long expectedVersion,
        CancellationToken cancellationToken = default)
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
        IPartyRepository parties)
    {
        Accounts = accounts;
        Characters = characters;
        Parties = parties;
    }

    public IAccountRepository Accounts { get; }

    public ICharacterRepository Characters { get; }

    public IPartyRepository Parties { get; }

    public IUnitOfWork UnitOfWork { get; } = new NoopUnitOfWork();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakePersistenceStoreFactory : IPersistenceStoreFactory
{
    public FakePersistenceStoreFactory(
        IAccountRepository accounts,
        ICharacterRepository characters,
        IPartyRepository parties)
    {
        Accounts = accounts;
        Characters = characters;
        Parties = parties;
        if (accounts is FakeAccountRepository fakeAccounts)
        {
            fakeAccounts.Characters = characters as FakeCharacterRepository;
        }
    }

    public IAccountRepository Accounts { get; }

    public ICharacterRepository Characters { get; }

    public IPartyRepository Parties { get; }

    public Task<IPersistenceScope> OpenScopeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IPersistenceScope>(new FakePersistenceScope(Accounts, Characters, Parties));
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
