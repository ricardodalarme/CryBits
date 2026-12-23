using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// A PostgreSQL container shared by the provider tests.
/// </summary>
/// <remarks>
/// <para>
/// Docker is optional by default: when it is unavailable every PostgreSQL test is skipped with an
/// explicit reason instead of failing, because the SQLite suite already covers the same behavior.
/// </para>
/// <para>
/// Set <c>CRYBITS_REQUIRE_POSTGRES=1</c> (or <c>true</c>) to make PostgreSQL mandatory. Then a broken
/// Docker path fails the run instead of silently skipping, which is the mode a pre-W7-H Docker-backed
/// verification run must use.
/// </para>
/// </remarks>
internal static class PostgresTestServer
{
    private const string RequiredVariable = "CRYBITS_REQUIRE_POSTGRES";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static PostgreSqlContainer? _container;
    private static string? _skipReason;

    /// <summary>Returns <see langword="true"/> when PostgreSQL tests must not be skipped.</summary>
    private static bool IsRequired =>
        Environment.GetEnvironmentVariable(RequiredVariable) is { Length: > 0 } value
        && (value == "1"
            || (bool.TryParse(value, out var required) && required));

    /// <summary>Starts the container on first use and returns its connection string.</summary>
    /// <returns>The container connection string.</returns>
    public static async Task<string> GetConnectionStringAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_skipReason is not null)
            {
                SkipOrFail(_skipReason);
            }

            if (_container is not null)
            {
                return _container.GetConnectionString();
            }

            try
            {
                var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
                await container.StartAsync().ConfigureAwait(false);
                _container = container;
                return container.GetConnectionString();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _skipReason =
                    "PostgreSQL provider tests require Docker; Testcontainers could not start: " +
                    $"{exception.GetType().Name}: {exception.Message}. " +
                    $"Set {RequiredVariable}=1 to make this a failure instead of a skip, and run the " +
                    "Docker-backed suite before W7-H.";
                SkipOrFail(_skipReason);
            }

            return string.Empty;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static void SkipOrFail(string reason)
    {
        if (IsRequired)
        {
            Assert.Fail(reason);
        }

        Assert.Skip(reason);
    }
}

/// <summary>
/// A migrated PostgreSQL database with a reset between tests.
/// </summary>
internal sealed class PostgresTestDatabase : ProviderTestDatabase, IAsyncDisposable
{
    private PostgresTestDatabase(string connectionString)
    {
        ConnectionString = connectionString;
    }

    /// <inheritdoc />
    public override string ConnectionString { get; }

    /// <summary>Resets the shared database and returns a migrated instance.</summary>
    /// <returns>The database.</returns>
    public static async Task<PostgresTestDatabase> CreateAsync()
    {
        var connectionString = await PostgresTestServer.GetConnectionStringAsync().ConfigureAwait(false);
        var database = new PostgresTestDatabase(connectionString);
        await database.MigrateAsync().ConfigureAwait(false);
        await database.ResetAsync().ConfigureAwait(false);
        return database;
    }

    /// <inheritdoc />
    public override EfPersistenceStore CreateStore() =>
        EfPersistenceStore.CreatePostgres(ConnectionString);

    /// <summary>Creates a typed PostgreSQL context over this database.</summary>
    /// <returns>A new context the caller disposes.</returns>
    public PostgresCryBitsDbContext CreateContext() => new(ConnectionString);

    /// <inheritdoc />
    public override CryBitsDbContext CreateDbContext() => CreateContext();

    /// <summary>Deletes every durable row, leaving the schema in place.</summary>
    /// <returns>A task that completes when the tables are empty.</returns>
    public async Task ResetAsync()
    {
        await using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            DELETE FROM outbox_messages;
            DELETE FROM admin_audit;
            DELETE FROM bans;
            DELETE FROM party_members;
            DELETE FROM parties;
            DELETE FROM characters;
            DELETE FROM content_revisions WHERE "ParentId" IS NOT NULL;
            DELETE FROM content_revisions;
            DELETE FROM accounts;
            """).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
