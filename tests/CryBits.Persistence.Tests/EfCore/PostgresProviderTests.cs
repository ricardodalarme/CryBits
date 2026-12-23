using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// The provider matrix against a real PostgreSQL server, skipped when Docker is unavailable.
/// </summary>
/// <remarks>
/// The class shares one container and resets its tables per test, so it runs sequentially. Every test
/// would also pass on SQLite; these exercise the PostgreSQL-specific parts: <c>jsonb</c>,
/// <c>timestamptz</c>, SQLSTATE duplicate mapping, the filtered single-live index, and the advisory-lock
/// migration path.
/// </remarks>
public sealed class PostgresProviderTests
{
    // Here rather than with the other trade tests: this class alone may reset the shared database.
    [Fact]
    public async Task Postgres_keeps_every_item_when_the_trade_write_stops_at_any_step()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await TradeSaveTests.StopAtEveryStepAsync(database);
    }

    [Fact]
    public async Task Migrations_ApplyFromEmptyAndAreIdempotent()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await database.MigrateAsync();

        await using var context = database.CreateContext();
        var verify = await EfPersistenceSchema.VerifyAsync(context);

        Assert.True(verify.IsSuccess, verify.IsFailure ? verify.Error.Message : null);
        var applied = await context.Database.GetAppliedMigrationsAsync();
        Assert.NotEmpty(applied);

        await database.MigrateAsync();
        var again = await context.Database.GetAppliedMigrationsAsync();
        Assert.Equal([.. applied], [.. again]);
    }

    [Fact]
    public async Task Migrations_AddBansAndAdminAuditToAFilledDatabaseWithoutLosingRows()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using (var context = database.CreateContext())
        {
            await context.Database.ExecuteSqlRawAsync(
                "DROP SCHEMA public CASCADE; CREATE SCHEMA public;");
        }

        await using (var context = database.CreateContext())
        {
            await context.GetService<IMigrator>()
                .MigrateAsync("20261223000113_AddAccountEmailAndResetToken");
        }

        var account = TestData.Account();
        await using (var store = database.CreateStore())
        {
            var stored = await store.Accounts.CreateAsync(account);
            Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Message : null);
        }

        await using (var context = database.CreateContext())
        {
            await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
        }

        await using (var context = database.CreateContext())
        {
            var tables = await context.Database
                .SqlQueryRaw<string>(
                    "SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
                .ToListAsync();
            Assert.Contains("bans", tables);
            Assert.Contains("admin_audit", tables);
        }

        await using (var store = database.CreateStore())
        {
            var loaded = await store.Accounts.GetAsync(account.Id);
            Assert.True(loaded.IsSuccess, loaded.IsFailure ? loaded.Error.Message : null);
            Assert.Equal(account.UsernameDisplay, loaded.Value.UsernameDisplay);

            var ban = new BanRecord(
                Guid.NewGuid(),
                BanKind.Account,
                account.Id.ToString("D"),
                "migrated",
                "host",
                TestData.Created);
            Assert.True((await store.Bans.CreateAsync(ban)).IsSuccess);
            var audit = new AdminAuditRecord(
                Guid.NewGuid(),
                TestData.Created,
                "host",
                Guid.Empty,
                3,
                "ban",
                "alice",
                "succeeded",
                string.Empty);
            Assert.True((await store.AdminAudit.RecordAsync(audit)).IsSuccess);
        }
    }

    [Fact]
    public async Task Migrations_AddNullableRecoveryCodeColumnsWithExpectedLengths()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var context = database.CreateContext();

        var columns = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT column_name || ':' || data_type || ':' || is_nullable || ':' ||
                       coalesce(character_maximum_length::text, '') AS "Value"
                FROM information_schema.columns
                WHERE table_name = 'accounts'
                  AND column_name IN ('RecoveryCodeHash', 'RecoveryCodeScheme')
                ORDER BY column_name
                """)
            .ToListAsync();

        Assert.Equal(
            ["RecoveryCodeHash:character varying:YES:256", "RecoveryCodeScheme:character varying:YES:64"],
            columns);
    }

    [Fact]
    public async Task Migrations_AddNullableEmailAndResetTokenColumnsWithExpectedLengths()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var context = database.CreateContext();

        var columns = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT column_name || ':' || data_type || ':' || is_nullable || ':' ||
                       coalesce(character_maximum_length::text, '') AS "Value"
                FROM information_schema.columns
                WHERE table_name = 'accounts'
                  AND column_name IN (
                      'Email',
                      'PasswordResetTokenExpiresAt',
                      'PasswordResetTokenHash',
                      'PasswordResetTokenScheme')
                ORDER BY column_name
                """)
            .ToListAsync();

        Assert.Equal(
            [
                "Email:character varying:YES:254",
                "PasswordResetTokenExpiresAt:timestamp with time zone:YES:",
                "PasswordResetTokenHash:character varying:YES:256",
                "PasswordResetTokenScheme:character varying:YES:64",
            ],
            columns);
    }


    [Fact]
    public async Task Bans_and_admin_audit_round_trip_across_store_scopes()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var ban = new BanRecord(
            Guid.Parse("dddddddd-0000-4000-8000-000000000001"),
            BanKind.Account,
            TestData.AccountId.ToString("D"),
            "postgres reason",
            "host",
            TestData.Created);
        var audit = new AdminAuditRecord(
            Guid.Parse("eeeeeeee-0000-4000-8000-000000000001"),
            TestData.Updated,
            "account:moderator",
            TestData.AccountId,
            1,
            "kick",
            "alice",
            "denied",
            "admin.unauthorized");

        await using (var store = database.CreateStore())
        {
            Assert.True((await store.Bans.CreateAsync(ban)).IsSuccess);
            Assert.Equal(PersistenceErrors.Duplicate, (await store.Bans.CreateAsync(ban)).Error.Code);
            Assert.True((await store.AdminAudit.RecordAsync(audit)).IsSuccess);
        }

        await using (var restarted = database.CreateStore())
        {
            var loaded = await restarted.Bans.GetAsync(BanKind.Account, TestData.AccountId.ToString("D"));
            Assert.True(loaded.IsSuccess, loaded.IsFailure ? loaded.Error.Message : null);
            Assert.Equal(ban.Reason, loaded.Value.Reason);

            var listed = await restarted.AdminAudit.ListRecentAsync(5);
            Assert.True(listed.IsSuccess, listed.IsFailure ? listed.Error.Message : null);
            var entry = Assert.Single(listed.Value);
            Assert.Equal(audit.Id, entry.Id);
            Assert.Equal("admin.unauthorized", entry.ErrorCode);

            Assert.True((await restarted.Bans.DeleteAsync(BanKind.Account, TestData.AccountId.ToString("D"))).IsSuccess);
            Assert.Equal(PersistenceErrors.NotFound, (await restarted.Bans.GetAsync(BanKind.Account, TestData.AccountId.ToString("D"))).Error.Code);
        }
    }

    [Fact]
    public async Task Account_DuplicateMapsToDuplicateAndConflictIsDetected()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        Assert.True((await store.Accounts.CreateAsync(TestData.Account())).IsSuccess);

        var duplicate = await store.Accounts.CreateAsync(TestData.Account(id: TestData.OtherAccountId));
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);

        var winner = await store.Accounts.UpdateAsync(
            TestData.Account() with { PasswordHash = "hash:winner", UpdatedAt = TestData.Updated },
            expectedVersion: 0);
        Assert.True(winner.IsSuccess);

        var loser = await store.Accounts.UpdateAsync(
            TestData.Account() with { PasswordHash = "hash:loser", UpdatedAt = TestData.Updated },
            expectedVersion: 0);
        Assert.Equal(PersistenceErrors.Conflict, loser.Error.Code);

        var stored = await store.Accounts.GetAsync(TestData.AccountId);
        Assert.Equal("hash:winner", stored.Value.PasswordHash);
        Assert.Equal(1, stored.Value.Version);
    }

    [Fact]
    public async Task Account_DeleteRemovesItsCharactersAndPartyRows()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var accountId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        var leaderId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
        var memberId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
        await database.SeedTwoCharactersAsync(leaderId, memberId);

        await using (var store = database.CreateStore())
        {
            var party = TestData.Party(leader: leaderId, members: [leaderId, memberId]);
            var created = await store.Parties.CreateAsync(party);
            Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

            var deleted = await store.Accounts.DeleteAsync(accountId, expectedVersion: 0);
            Assert.True(deleted.IsSuccess, deleted.IsFailure ? deleted.Error.Message : null);
        }

        await using var verify = database.CreateStore();
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Accounts.GetAsync(accountId)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Characters.GetAsync(leaderId)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Characters.GetAsync(memberId)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await verify.Parties.GetByCharacterAsync(leaderId)).Error.Code);
    }

    [Fact]
    public async Task Character_JsonbRoundTripsTheWholeDocument()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var character = TestData.Character(state: ProviderTestData.RichState());
        await database.SeedAsync(character);

        await using var context = database.CreateContext();
        var columnType = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT data_type AS "Value"
                FROM information_schema.columns
                WHERE table_name = 'characters' AND column_name = 'StateJson'
                """)
            .SingleAsync();
        Assert.Equal("jsonb", columnType);

        await using var store = database.CreateStore();
        var stored = await store.Characters.GetAsync(character.Id);
        Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Message : null);
        Assert.True(character.State.ContentEquals(stored.Value.State));
    }

    [Fact]
    public async Task Character_NoLostUpdate()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using var first = database.CreateStore();
        await using var second = database.CreateStore();
        var firstView = await first.Characters.GetAsync(character.Id);
        var secondView = await second.Characters.GetAsync(character.Id);

        var winner = await first.Characters.UpdateAsync(
            firstView.Value.WithState(
                firstView.Value.State with { Level = 6 },
                firstView.Value.ContentRevision,
                TestData.Updated,
                null),
            firstView.Value.Version);
        Assert.True(winner.IsSuccess);

        var loser = await second.Characters.UpdateAsync(
            secondView.Value.WithState(
                secondView.Value.State with { Level = 7 },
                secondView.Value.ContentRevision,
                TestData.Updated,
                null),
            secondView.Value.Version);
        Assert.Equal(PersistenceErrors.Conflict, loser.Error.Code);

        var reloaded = await first.Characters.GetAsync(character.Id);
        Assert.Equal(6, reloaded.Value.State.Level);
        Assert.Equal(1, reloaded.Value.Version);
    }

    [Fact]
    public async Task Party_EnforcesOnePartyPerCharacter()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await database.SeedTwoCharactersAsync(TestData.CharacterId, TestData.OtherCharacterId);

        await using var store = database.CreateStore();
        Assert.True((await store.Parties.CreateAsync(TestData.Party())).IsSuccess);

        var other = TestData.Party(
            id: Guid.Parse("66666666-0000-0000-0000-0000000000bb"),
            leader: TestData.OtherCharacterId,
            members: [TestData.CharacterId, TestData.OtherCharacterId]);
        var duplicate = await store.Parties.CreateAsync(other);

        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
        var member = await store.Parties.AddMemberAsync(
            TestData.PartyId,
            TestData.OtherCharacterId,
            expectedVersion: 0);
        Assert.True(member.IsSuccess);
        Assert.Equal(1, member.Value.Version);
    }

    [Fact]
    public async Task Outbox_EnqueueProcessAndRetry()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var message = TestData.Outbox();
        Assert.True((await store.Outbox.EnqueueAsync(message)).IsSuccess);

        var duplicate = await store.Outbox.EnqueueAsync(message);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);

        // The system clock is authoritative for dequeue eligibility; a fixed 2026-01-01 timestamp
        // would already be due on any later run and make this assertion time-bombed.
        var retryAt = DateTimeOffset.UtcNow.AddMinutes(1);
        Assert.True((await store.Outbox.MarkFailedAsync(
            message.Id,
            TestData.Updated,
            "transport down",
            retryAt)).IsSuccess);

        await using var context = database.CreateContext();
        var row = await context.OutboxMessages.FindAsync(message.Id);
        Assert.NotNull(row);
        Assert.Equal(1, row.Attempts);
        Assert.Equal(retryAt, row.NextAttemptAt);
        Assert.Empty((await store.Outbox.DequeueBatchAsync(10)).Value);

        for (var attempt = 1; attempt < OutboxMessage.MaxAttempts; attempt++)
        {
            Assert.True((await store.Outbox.MarkFailedAsync(message.Id, TestData.Updated, "still down")).IsSuccess);
        }

        await using var reloaded = database.CreateContext();
        var poisoned = await reloaded.OutboxMessages.FindAsync(message.Id);
        Assert.NotNull(poisoned);
        Assert.NotNull(poisoned.DeadLetteredAt);
        Assert.Equal(OutboxMessage.MaxAttempts, poisoned.Attempts);
    }

    [Fact]
    public async Task ContentRevisions_KeepASingleLiveRevision()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(ProviderTestData.RevisionA));
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionB,
            createdAt: TestData.Created.AddHours(1)));

        await using var store = database.CreateStore();
        Assert.True((await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated)).IsSuccess);

        var second = await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionB.Value,
            TestData.Updated.AddMinutes(1));
        Assert.True(second.IsSuccess, second.IsFailure ? second.Error.Message : null);

        var live = await store.ContentRevisions.ListAsync(ContentRevisionStatus.Live);
        Assert.Single(live.Value);
        Assert.Equal(ProviderTestData.RevisionB.Value, live.Value[0].Id);

        var verify = await EfPersistenceSchema.VerifyLiveRevisionAsync(
            database.CreateContext(),
            ProviderTestData.RevisionB,
            ProviderTestData.SchemaHash);
        Assert.True(verify.IsSuccess, verify.IsFailure ? verify.Error.Message : null);
    }

    [Fact]
    public async Task Transaction_CommitAndRollback()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var committed = await store.UnitOfWork.BeginTransactionAsync();
        Assert.True((await store.Accounts.CreateAsync(TestData.Account())).IsSuccess);
        Assert.True((await committed.Value.CommitAsync()).IsSuccess);
        await committed.Value.DisposeAsync();
        Assert.True((await store.Accounts.GetAsync(TestData.AccountId)).IsSuccess);

        var rolledBack = await store.UnitOfWork.BeginTransactionAsync();
        Assert.True((await store.Accounts.CreateAsync(
            TestData.Account(id: TestData.OtherAccountId, usernameNormalized: "bob", usernameDisplay: "Bob"))).IsSuccess);
        Assert.True((await rolledBack.Value.RollbackAsync()).IsSuccess);
        await rolledBack.Value.DisposeAsync();

        var missing = await store.Accounts.GetAsync(TestData.OtherAccountId);
        Assert.Equal(PersistenceErrors.NotFound, missing.Error.Code);
    }

    [Fact]
    public async Task Restart_ReadsTheLatestCommittedSnapshot()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);

        await using (var first = database.CreateStore())
        {
            var loaded = await first.Characters.GetAsync(character.Id);
            var saved = await first.Characters.UpdateAsync(
                loaded.Value.WithState(
                    loaded.Value.State with { Level = 15 },
                    loaded.Value.ContentRevision,
                    TestData.Updated,
                    TestData.Updated),
                loaded.Value.Version);
            Assert.True(saved.IsSuccess);
        }

        await using var restarted = database.CreateStore();
        var reloaded = await restarted.Characters.GetAsync(character.Id);
        Assert.Equal(15, reloaded.Value.State.Level);
        Assert.Equal(1, reloaded.Value.Version);
    }

    [Fact]
    public async Task DuplicateCharacterName_MapsToDuplicate()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var account = TestData.Account();
        await database.SeedAsync(TestData.Character(), account);

        await using var store = database.CreateStore();
        var duplicate = await store.Characters.CreateAsync(
            TestData.Character(
                id: TestData.OtherCharacterId,
                accountId: account.Id,
                nameNormalized: "aria",
                nameDisplay: "Aria"));

        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
    }
}
