using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// A PostgreSQL container shared by the provider tests, each of which gets its own database in it.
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
/// A migrated PostgreSQL database that one test owns and drops when it is done.
/// </summary>
/// <remarks>
/// Test classes run in parallel against one container, so sharing a database would let one test
/// delete the rows of another.
/// </remarks>
internal sealed class PostgresTestDatabase : ProviderTestDatabase, IAsyncDisposable
{
    private readonly string _server;
    private readonly string _name;

    private PostgresTestDatabase(string server, string name)
    {
        _server = server;
        _name = name;
        ConnectionString = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
    }

    /// <inheritdoc />
    public override string ConnectionString { get; }

    /// <summary>Creates a new migrated database.</summary>
    /// <returns>The database, which the caller disposes.</returns>
    public static async Task<PostgresTestDatabase> CreateAsync()
    {
        var server = await PostgresTestServer.GetConnectionStringAsync().ConfigureAwait(false);
        var database = new PostgresTestDatabase(server, $"crybits_{Guid.NewGuid():N}");
        await database.ExecuteOnServerAsync($"CREATE DATABASE {database._name}").ConfigureAwait(false);
        await database.MigrateAsync().ConfigureAwait(false);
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

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // Every database has its own pool; idle connections would add up to the server's limit.
        await using (var connection = new NpgsqlConnection(ConnectionString))
        {
            NpgsqlConnection.ClearPool(connection);
        }

        await ExecuteOnServerAsync($"DROP DATABASE {_name} WITH (FORCE)").ConfigureAwait(false);
    }

    private async Task ExecuteOnServerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_server);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
