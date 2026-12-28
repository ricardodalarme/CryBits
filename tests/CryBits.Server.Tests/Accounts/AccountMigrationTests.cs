using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Server.Accounts;
using CryBits.Server.Setup;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CryBits.Server.Tests.Accounts;

/// <summary>
/// Verifies that an account created before recovery codes existed still reads and authenticates after the
/// recovery-code migration.
/// </summary>
public sealed class AccountMigrationTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public async Task Existing_account_from_before_the_recovery_columns_reads_and_authenticates()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), $"crybits-account-migration-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={path};Pooling=False";
        try
        {
            var hasher = new Argon2IdPasswordHasher(Fast);
            var passwordHash = await hasher.HashAsync("secret", ct);
            var accountId = Guid.Parse("bbbbbbbb-1111-4111-8111-bbbbbbbbbbbb");
            var createdTicks = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero).UtcTicks;

            await using (var context = new SqliteCryBitsDbContext(connection))
            {
                await context.GetService<IMigrator>().MigrateAsync("20261023214336_Initial", ct);
                await context.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO "accounts"
                        ("Id", "UsernameNormalized", "UsernameDisplay", "PasswordHash", "PasswordScheme",
                         "Access", "Status", "Version", "CreatedAt", "UpdatedAt")
                    VALUES
                        ({accountId}, {"ALICE"}, {"Alice"}, {passwordHash}, {hasher.Scheme},
                         {(short)0}, {(short)0}, {0L}, {createdTicks}, {createdTicks});
                    """,
                    ct
                );
            }

            await using (var context = new SqliteCryBitsDbContext(connection))
            {
                await EfPersistenceSchema.ApplyMigrationsAsync(context, ct);
            }

            var factory = new EfPersistenceStoreFactory(() => EfPersistenceStore.CreateSqlite(connection));
            var authentication = new AuthenticationService(factory, hasher);

            var result = await authentication.AuthenticateAsync("alice", "secret", cancellationToken: ct);

            Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
            Assert.Equal(accountId, result.Value.Account.Id);
            Assert.Null(result.Value.Account.RecoveryCodeHash);
            Assert.Null(result.Value.Account.RecoveryCodeScheme);
        }
        finally
        {
            TryDelete(path);
            TryDelete(path + "-wal");
            TryDelete(path + "-shm");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leaked handle on a temporary file must not fail a test run.
        }
    }
}
