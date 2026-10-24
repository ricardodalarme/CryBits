using CryBits.Content.Service.Persistence;
using Npgsql;
using Testcontainers.PostgreSql;

#pragma warning disable xUnit1051

namespace CryBits.Content.Service.Tests.Infrastructure;

/// <summary>
/// A PostgreSQL container shared by the content-service integration tests.
/// </summary>
/// <remarks>
/// Docker is optional: when it is unavailable the database tests skip with an explicit reason. Set
/// <c>CRYBITS_REQUIRE_POSTGRES=1</c> to make a broken Docker path fail instead, which is the mode a CI
/// gate must use.
/// </remarks>
internal static class PostgresTestServer
{
    private const string RequiredVariable = "CRYBITS_REQUIRE_POSTGRES";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static PostgreSqlContainer? _container;
    private static string? _skipReason;

    private static bool IsRequired =>
        Environment.GetEnvironmentVariable(RequiredVariable) is { Length: > 0 } value
        && (value == "1" || (bool.TryParse(value, out var required) && required));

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
                    "Content-service database tests require Docker; Testcontainers could not start: " +
                    $"{exception.GetType().Name}: {exception.Message}. " +
                    $"Set {RequiredVariable}=1 to make this a failure instead of a skip.";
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

/// <summary>Creates isolated content databases on the shared PostgreSQL container.</summary>
internal static class ContentTestDatabase
{
    public static async Task<string> CreateAsync()
    {
        var admin = await PostgresTestServer.GetConnectionStringAsync().ConfigureAwait(false);
        var name = "content_" + Path.GetRandomFileName().Replace(".", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE \"{name}\"";
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var builder = new NpgsqlConnectionStringBuilder(admin) { Database = name };
        return builder.ConnectionString;
    }
}
