using CryBits.Server.Options;

namespace CryBits.Server.Tests.Options;

/// <summary>Verifies the typed server options fail fast on invalid values.</summary>
public sealed class ServerOptionsValidatorTests
{
    private readonly ServerOptionsValidator _validator = new();

    [Fact]
    public void Valid_options_pass()
    {
        var options = Valid();

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Invalid_tick_rate_is_rejected(int rate)
    {
        var result = _validator.Validate(null, Valid() with { TickRate = rate });

        Assert.False(result.Succeeded);
        Assert.Contains("TickRate", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public void Invalid_snapshot_rate_is_rejected(int rate)
    {
        var result = _validator.Validate(null, Valid() with { SnapshotRate = rate });

        Assert.False(result.Succeeded);
        Assert.Contains("SnapshotRate", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_connection_string_is_rejected()
    {
        var options = Valid() with
        {
            ConnectionString = "",
            Persistence = new ServerPersistenceOptions { ConnectionString = "" },
        };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("connection string", result.FailureMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Persistence_connection_string_satisfies_the_requirement()
    {
        var options = Valid() with
        {
            ConnectionString = "",
            Persistence = new ServerPersistenceOptions { ConnectionString = "Data Source=:memory:" },
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Invalid_session_capacity_is_rejected(int capacity)
    {
        var result = _validator.Validate(null, Valid() with { SessionInboxCapacity = capacity });

        Assert.False(result.Succeeded);
        Assert.Contains("SessionInboxCapacity", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Negative_max_sessions_is_rejected()
    {
        var result = _validator.Validate(null, Valid() with { MaxSessions = -1 });

        Assert.False(result.Succeeded);
        Assert.Contains("MaxSessions", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not-a-uri")]
    [InlineData("ftp://localhost:5000")]
    [InlineData("/relative")]
    public void Invalid_content_endpoint_is_rejected(string endpoint)
    {
        var result = _validator.Validate(null, Valid() with { ContentServiceEndpoint = endpoint });

        Assert.False(result.Succeeded);
        Assert.Contains("ContentServiceEndpoint", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_interest_radius_is_rejected()
    {
        var result = _validator.Validate(null, Valid() with { InterestRadiusChunks = 99 });

        Assert.False(result.Succeeded);
        Assert.Contains("InterestRadiusChunks", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_quic_port_is_rejected()
    {
        var result = _validator.Validate(
            null,
            Valid() with { Quic = new QuicServerOptions { ListenPort = 70_000 } });

        Assert.False(result.Succeeded);
        Assert.Contains("ListenPort", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Negative_persistence_capacity_is_rejected()
    {
        var result = _validator.Validate(
            null,
            Valid() with { Persistence = new ServerPersistenceOptions { SnapshotQueueCapacity = -1 } });

        Assert.False(result.Succeeded);
        Assert.Contains("SnapshotQueueCapacity", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Password_hashing_costs_above_the_decode_cap_are_rejected()
    {
        var options = Valid() with
        {
            PasswordHashing = new PasswordHashingOptions
            {
                MemorySizeKb = CryBits.Server.Auth.Argon2Parameters.MaxDecodedMemorySizeKb + 1,
                Iterations = CryBits.Server.Auth.Argon2Parameters.MaxDecodedIterations + 1,
                Parallelism = CryBits.Server.Auth.Argon2Parameters.MaxDecodedParallelism + 1,
            },
        };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("MemorySizeKb", result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("Iterations", result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("Parallelism", result.FailureMessage, StringComparison.Ordinal);
    }

    private static ServerOptions Valid() => new()
    {
        ConnectionString = "Host=localhost;Database=crybits",
        ContentServiceEndpoint = "https://content.example.test",
        Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Postgres },
    };
}
