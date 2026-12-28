using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Persistence.Models;
#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// Migration and schema verification coverage for the SQLite provider.
/// </summary>
public sealed class SqliteMigrationTests
{
    [Fact]
    public async Task Migrations_ApplyFromAnEmptyDatabase()
    {
        await using var database = SqliteTestDatabase.CreateEmpty();
        await database.MigrateAsync();

        await using var context = database.CreateContext();
        var applied = await context.Database.GetAppliedMigrationsAsync();
        Assert.NotEmpty(applied);

        var tables = await TableNamesAsync(context);
        Assert.Contains("accounts", tables);
        Assert.Contains("characters", tables);
        Assert.DoesNotContain("parties", tables);
        Assert.DoesNotContain("party_members", tables);
        Assert.Contains("content_revisions", tables);
        Assert.Contains("outbox_messages", tables);
        Assert.Contains("bans", tables);
        Assert.Contains("admin_audit", tables);
    }

    [Fact]
    public async Task Migrations_AreIdempotent()
    {
        await using var database = SqliteTestDatabase.CreateEmpty();
        await database.MigrateAsync();
        var first = await AppliedAsync(database);
        await database.MigrateAsync();
        var second = await AppliedAsync(database);

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Verify_SucceedsOnACurrentSchema()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();

        var result = await EfPersistenceSchema.VerifyAsync(context);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    [Fact]
    public async Task Verify_ReportsAMissingMigration()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var context = database.CreateContext())
        {
            await context.Database.ExecuteSqlRawAsync("DELETE FROM \"__EFMigrationsHistory\"");
        }

        await using var verifyContext = database.CreateContext();
        var result = await EfPersistenceSchema.VerifyAsync(verifyContext);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
        Assert.Contains("pending migrations", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verify_ReturnsAFailureForAnUnmigratedDatabase()
    {
        await using var database = SqliteTestDatabase.CreateEmpty();
        await using var context = database.CreateContext();

        var result = await EfPersistenceSchema.VerifyAsync(context);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task Verify_ReturnsAFailureWhenTheDatabaseCannotBeOpened()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.db");
        await using var context = new SqliteCryBitsDbContext($"Data Source={path};Pooling=False");

        var result = await EfPersistenceSchema.VerifyAsync(context);

        // A provider failure must surface as a Result, never as a thrown exception. EF Core reports an
        // unreadable history as "no applied migrations", which is the same startup verdict.
        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task Verify_ReturnsUnavailableWhenTheHistoryTableIsUnreadable()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.ExecuteSqlAsync(
            """
            DROP TABLE "__EFMigrationsHistory";
            CREATE TABLE "__EFMigrationsHistory" ("Bogus" TEXT NOT NULL);
            """
        );

        await using var context = database.CreateContext();
        var result = await EfPersistenceSchema.VerifyAsync(context);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.Unavailable, result.Error.Code);
    }

    [Fact]
    public async Task Migrations_CreateTheUniqueAndSingleLiveIndexes()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();

        var indexes = await context
            .Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'index'")
            .ToListAsync();

        Assert.Contains("ux_accounts_username_normalized", indexes);
        Assert.Contains("ux_characters_name_normalized", indexes);
        Assert.Contains("ux_content_revisions_live", indexes);
        Assert.Contains("ix_outbox_messages_pending", indexes);
        Assert.Contains("ux_bans_kind_target", indexes);
        Assert.Contains("ix_admin_audit_occurred_at", indexes);
    }

    [Fact]
    public async Task Migrations_CreateTheAccountRecoveryCodeColumns()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();

        var columns = await context
            .Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('accounts')")
            .ToListAsync();

        Assert.Contains("RecoveryCodeHash", columns);
        Assert.Contains("RecoveryCodeScheme", columns);
    }

    [Fact]
    public async Task Migrations_CreateTheResetTokenColumnsAndNoEmailColumn()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();

        var columns = await context
            .Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('accounts')")
            .ToListAsync();

        Assert.DoesNotContain("Email", columns);
        Assert.Contains("PasswordResetTokenHash", columns);
        Assert.Contains("PasswordResetTokenScheme", columns);
        Assert.Contains("PasswordResetTokenExpiresAt", columns);
    }

    [Fact]
    public async Task VerifyLiveRevision_FailsWhenNothingIsLive()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var context = database.CreateContext();

        var result = await EfPersistenceSchema.VerifyLiveRevisionAsync(
            context,
            ProviderTestData.RevisionA,
            ProviderTestData.SchemaHash
        );

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task VerifyLiveRevision_FailsOnARevisionMismatch()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(ProviderTestData.RevisionA, ContentRevisionStatus.Live));

        await using var context = database.CreateContext();
        var result = await EfPersistenceSchema.VerifyLiveRevisionAsync(
            context,
            ProviderTestData.RevisionB,
            ProviderTestData.SchemaHash
        );

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task VerifyLiveRevision_SucceedsForTheLiveRevision()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(ProviderTestData.RevisionA, ContentRevisionStatus.Live));

        await using var context = database.CreateContext();
        var result = await EfPersistenceSchema.VerifyLiveRevisionAsync(
            context,
            ProviderTestData.RevisionA,
            ProviderTestData.SchemaHash
        );

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    private static async Task<string[]> AppliedAsync(SqliteTestDatabase database)
    {
        await using var context = database.CreateContext();
        return [.. await context.Database.GetAppliedMigrationsAsync()];
    }

    private static async Task<List<string>> TableNamesAsync(SqliteCryBitsDbContext context) =>
        await context
            .Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'table'")
            .ToListAsync();
}
