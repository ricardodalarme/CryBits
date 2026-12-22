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
    public void Empty_postgres_connection_string_is_rejected()
    {
        var options = Valid() with
        {
            ConnectionString = "",
            Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Postgres },
        };

        var result = _validator.Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("connection string", result.FailureMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sqlite_needs_no_configuration()
    {
        var options = new ServerOptions();

        Assert.True(_validator.Validate(null, options).Succeeded);
        Assert.Equal("Data Source=crybits.db", options.ResolveConnectionString());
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

    [Fact]
    public void Invalid_interest_radius_is_rejected()
    {
        var result = _validator.Validate(null, Valid() with { InterestRadiusChunks = 99 });

        Assert.False(result.Succeeded);
        Assert.Contains("InterestRadiusChunks", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_listen_port_is_rejected()
    {
        var result = _validator.Validate(
            null,
            Valid() with { Network = new ServerNetworkOptions { ListenPort = 70_000 } });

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

    /// <summary>An unconfigured zone list is valid: the layout serves the zones the game's maps name, or its default zone.</summary>
    [Fact]
    public void An_empty_zone_list_is_accepted()
    {
        var result = _validator.Validate(null, Valid() with { ZoneIds = [] });

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>Each configured zone identity must be a non-empty GUID.</summary>
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("")]
    public void An_invalid_zone_identity_is_rejected(string zone)
    {
        var result = _validator.Validate(
            null,
            Valid() with { ZoneIds = [Guid.Parse("11111111-1111-1111-1111-111111111111").ToString(), zone] });

        Assert.False(result.Succeeded);
        Assert.Contains("ZoneIds[1]", result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>A repeated zone identity is rejected instead of silently collapsing into one zone.</summary>
    [Fact]
    public void A_duplicate_zone_identity_is_rejected()
    {
        var zone = Guid.Parse("11111111-1111-1111-1111-111111111111").ToString();

        var result = _validator.Validate(null, Valid() with { ZoneIds = [zone, zone] });

        Assert.False(result.Succeeded);
        Assert.Contains("ZoneIds[1]", result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("repeats", result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>Distinct zone identities are accepted in declaration order.</summary>
    [Fact]
    public void Distinct_zone_identities_are_accepted()
    {
        var result = _validator.Validate(
            null,
            Valid() with
            {
                ZoneIds =
                [
                    Guid.Parse("11111111-1111-1111-1111-111111111111").ToString(),
                    Guid.Parse("22222222-2222-2222-2222-222222222222").ToString(),
                ],
            });

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>Zero is a legal world seed: the zone identity alone then seeds the streams.</summary>
    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL)]
    [InlineData(ulong.MaxValue)]
    public void A_world_seed_is_accepted_including_zero(ulong seed)
    {
        var result = _validator.Validate(null, Valid() with { ZoneWorldSeed = seed });

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    [Fact]
    public void Invite_only_requires_a_configured_code()
    {
        var result = _validator.Validate(
            null,
            Valid() with { RegistrationMode = RegistrationMode.InviteOnly });

        Assert.False(result.Succeeded);
        Assert.Contains("InviteCode", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Invite_only_accepts_a_single_code_or_a_list()
    {
        var single = _validator.Validate(
            null,
            Valid() with { RegistrationMode = RegistrationMode.InviteOnly, InviteCode = "join-us" });
        var list = _validator.Validate(
            null,
            Valid() with { RegistrationMode = RegistrationMode.InviteOnly, InviteCodes = ["one", "two"] });

        Assert.True(single.Succeeded, single.FailureMessage);
        Assert.True(list.Succeeded, list.FailureMessage);
    }

    [Fact]
    public void Blank_invite_code_entries_are_rejected()
    {
        var result = _validator.Validate(
            null,
            Valid() with { RegistrationMode = RegistrationMode.InviteOnly, InviteCodes = ["ok", " "] });

        Assert.False(result.Succeeded);
        Assert.Contains("InviteCodes", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Legacy_closed_flag_and_a_non_open_mode_conflict()
    {
        var result = _validator.Validate(
            null,
            Valid() with { OpenRegistration = false, RegistrationMode = RegistrationMode.InviteOnly, InviteCode = "x" });

        Assert.False(result.Succeeded);
        Assert.Contains("OpenRegistration", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Closed_mode_and_legacy_closed_flag_are_accepted()
    {
        Assert.True(_validator.Validate(null, Valid() with { RegistrationMode = RegistrationMode.Closed }).Succeeded);
        Assert.True(_validator.Validate(null, Valid() with { OpenRegistration = false }).Succeeded);
    }

    [Fact]
    public void Closed_mode_and_legacy_closed_flag_together_agree()
    {
        var options = Valid() with { OpenRegistration = false, RegistrationMode = RegistrationMode.Closed };

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.Equal(RegistrationMode.Closed, options.ResolveRegistrationMode());
    }

    private static ServerOptions Valid() => new()
    {
        ConnectionString = "Host=localhost;Database=crybits",
        Persistence = new ServerPersistenceOptions { Provider = ServerPersistenceProvider.Postgres },
    };
}
