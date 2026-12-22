using CryBits.Networking.Messages;
using CryBits.Persistence.Models;
using CryBits.Server.Auth;
using CryBits.Server.Options;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Tests.Auth;

/// <summary>Verifies registration modes, name refusals, recovery material and attempt limits.</summary>
public sealed class RegistrationServiceTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public async Task Open_mode_creates_an_account_that_can_log_in()
    {
        var (service, accounts, hasher) = Create(RegistrationMode.Open);
        var ct = TestContext.Current.CancellationToken;

        var result = await service.RegisterAsync("hero_1", "password-1", cancellationToken: ct);

        Assert.Equal(AccountError.None, result.Error);
        Assert.True(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.RecoveryCode));
        var account = Assert.Single(accounts.Accounts.Values);
        Assert.Equal("HERO_1", account.UsernameNormalized);
        Assert.Equal("hero_1", account.UsernameDisplay);
        Assert.True((await hasher.VerifyAsync(account.PasswordHash, "password-1", ct)).Succeeded);
        Assert.NotNull(account.RecoveryCodeHash);
        Assert.Equal(hasher.Scheme, account.RecoveryCodeScheme);
        Assert.True((await hasher.VerifyAsync(
            account.RecoveryCodeHash!,
            RecoveryCodes.Normalize(result.RecoveryCode!),
            ct)).Succeeded);
        var auth = new AuthenticationService(
            new FakePersistenceStoreFactory(accounts, new FakeCharacterRepository(), new FakePartyRepository()),
            hasher);
        Assert.True((await auth.AuthenticateAsync("hero_1", "password-1", cancellationToken: ct)).IsSuccess);
    }

    [Fact]
    public async Task Closed_mode_refuses_every_registration()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, _) = Create(RegistrationMode.Closed);

        var result = await service.RegisterAsync("hero", "password-1", cancellationToken: ct);

        Assert.Equal(AccountError.RegistrationClosed, result.Error);
        Assert.Null(result.RecoveryCode);
        Assert.Empty(accounts.Accounts);
    }

    [Fact]
    public async Task Invite_only_mode_requires_a_configured_code()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, _) = Create(RegistrationMode.InviteOnly, "secret-code");

        Assert.Equal(
            AccountError.InviteCodeRequired,
            (await service.RegisterAsync("hero", "password-1", cancellationToken: ct)).Error);
        Assert.Equal(
            AccountError.InviteCodeInvalid,
            (await service.RegisterAsync(
                "hero", "password-1", inviteCode: "wrong", cancellationToken: ct)).Error);
        Assert.Equal(
            AccountError.None,
            (await service.RegisterAsync(
                "hero", "password-1", inviteCode: "secret-code", cancellationToken: ct)).Error);
        Assert.Single(accounts.Accounts);
    }

    [Fact]
    public async Task Invite_only_refusals_do_not_depend_on_whether_the_name_exists()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, _, _) = Create(RegistrationMode.InviteOnly, "secret-code");
        Assert.Equal(
            AccountError.None,
            (await service.RegisterAsync(
                "existing", "password-1", inviteCode: "secret-code", cancellationToken: ct)).Error);

        var missingExisting = await service.RegisterAsync(
            "existing", "password-2", inviteCode: "wrong", cancellationToken: ct);
        var missingNew = await service.RegisterAsync(
            "brandnew", "password-2", inviteCode: "wrong", cancellationToken: ct);

        Assert.Equal(AccountError.InviteCodeInvalid, missingExisting.Error);
        Assert.Equal(AccountError.InviteCodeInvalid, missingNew.Error);
        Assert.Null(missingExisting.RecoveryCode);
        Assert.Null(missingNew.RecoveryCode);
    }

    [Theory]
    [InlineData("ab", AccountError.NameTooShort)]
    [InlineData("this_name_is_far_too_long", AccountError.NameTooLong)]
    [InlineData("bad name", AccountError.NameHasInvalidCharacters)]
    [InlineData("admin", AccountError.NameReserved)]
    [InlineData("adm1n", AccountError.NameLooksLikeAnother)]
    [InlineData("syst3m", AccountError.NameLooksLikeAnother)]
    [InlineData("5y573m", AccountError.NameLooksLikeAnother)]
    public async Task Bad_names_return_the_explicit_rule_error(string name, AccountError expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, _) = Create(RegistrationMode.Open);

        var result = await service.RegisterAsync(name, "password-1", cancellationToken: ct);

        Assert.Equal(expected, result.Error);
        Assert.Null(result.RecoveryCode);
        Assert.Empty(accounts.Accounts);
    }

    [Fact]
    public async Task A_taken_name_is_refused_and_no_plaintext_password_is_stored_or_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var logger = new RecordingLogger();
        var (service, accounts, _) = Create(RegistrationMode.Open, logger: logger);
        const string password = "correct-horse-battery-staple";

        var created = await service.RegisterAsync("hero", password, cancellationToken: ct);
        var duplicate = await service.RegisterAsync("HERO", "other-password", cancellationToken: ct);

        Assert.Equal(AccountError.None, created.Error);
        Assert.Equal(AccountError.NameTaken, duplicate.Error);
        Assert.Null(duplicate.RecoveryCode);

        Assert.Single(accounts.Accounts);
        var account = Assert.Single(accounts.Accounts.Values);
        Assert.DoesNotContain(password, account.PasswordHash, StringComparison.Ordinal);
        Assert.DoesNotContain(password, account.ToString(), StringComparison.Ordinal);
        Assert.NotNull(account.RecoveryCodeHash);
        Assert.DoesNotContain(created.RecoveryCode!, account.RecoveryCodeHash!, StringComparison.Ordinal);
        Assert.DoesNotContain(created.RecoveryCode!, account.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(created.RecoveryCode!, created.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(logger.Messages, message =>
            message.Contains(password, StringComparison.Ordinal)
            || message.Contains(created.RecoveryCode!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_address_is_limited_and_other_addresses_are_not()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, _, _) = Create(RegistrationMode.Open);

        for (var index = 0; index < RegistrationService.AttemptsPerAddressPerMinute; index++)
        {
            var result = await service.RegisterAsync(
                $"hero{index}",
                "password-1",
                address: "10.0.0.1",
                cancellationToken: ct);
            Assert.Equal(AccountError.None, result.Error);
        }

        Assert.Equal(
            AccountError.TooManyAttempts,
            (await service.RegisterAsync(
                "other", "password-1", address: "10.0.0.1", cancellationToken: ct)).Error);
        Assert.Equal(
            AccountError.None,
            (await service.RegisterAsync(
                "other", "password-1", address: "10.0.0.2", cancellationToken: ct)).Error);
    }

    [Fact]
    public async Task The_whole_server_is_limited_over_all_addresses()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, _, _) = Create(RegistrationMode.Open);

        for (var index = 0; index < RegistrationService.AttemptsPerMinute; index++)
        {
            var result = await service.RegisterAsync(
                $"hero{index}",
                "password-1",
                address: $"10.0.{index / 250}.{index % 250 + 1}",
                cancellationToken: ct);
            Assert.Equal(AccountError.None, result.Error);
        }

        Assert.Equal(
            AccountError.TooManyAttempts,
            (await service.RegisterAsync(
                "other", "password-1", address: "10.1.0.1", cancellationToken: ct)).Error);
    }

    [Fact]
    public async Task Refused_and_limited_attempts_do_not_hash()
    {
        var ct = TestContext.Current.CancellationToken;
        var hasher = new CountingPasswordHasher();
        var accounts = new FakeAccountRepository();
        var store = new FakePersistenceStoreFactory(accounts, new FakeCharacterRepository(), new FakePartyRepository());
        var invite = new RegistrationService(store, hasher, RegistrationMode.InviteOnly, ["one", "two"]);

        Assert.Equal(
            AccountError.InviteCodeInvalid,
            (await invite.RegisterAsync("hero", "password-1", inviteCode: "wrong", cancellationToken: ct)).Error);
        Assert.Equal(
            AccountError.NameReserved,
            (await invite.RegisterAsync("admin", "password-1", inviteCode: "one", cancellationToken: ct)).Error);
        Assert.Equal(0, hasher.HashCount);

        Assert.Equal(
            AccountError.None,
            (await invite.RegisterAsync("hero", "password-1", inviteCode: "two", cancellationToken: ct)).Error);
        Assert.Equal(2, hasher.HashCount);

        var open = new RegistrationService(store, hasher, RegistrationMode.Open);
        for (var index = 0; index < RegistrationService.AttemptsPerAddressPerMinute; index++)
        {
            Assert.Equal(
                AccountError.None,
                (await open.RegisterAsync(
                    $"other{index}", "password-1", address: "10.0.0.1", cancellationToken: ct)).Error);
        }

        var before = hasher.HashCount;
        Assert.Equal(
            AccountError.TooManyAttempts,
            (await open.RegisterAsync(
                "blocked", "password-1", address: "10.0.0.1", cancellationToken: ct)).Error);
        Assert.Equal(before, hasher.HashCount);
    }

    [Fact]
    public void Invite_only_mode_requires_at_least_one_invite_code()
    {
        Assert.Throws<ArgumentException>(() =>
            new RegistrationService(
                new FakePersistenceStoreFactory(
                    new FakeAccountRepository(),
                    new FakeCharacterRepository(),
                    new FakePartyRepository()),
                new Argon2IdPasswordHasher(Fast),
                RegistrationMode.InviteOnly));
    }

    [Fact]
    public async Task Recovery_code_hash_verifies_normalized_typed_variants()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, hasher) = Create(RegistrationMode.Open);

        var result = await service.RegisterAsync("hero", "password-1", cancellationToken: ct);

        Assert.Equal(AccountError.None, result.Error);
        var shown = result.RecoveryCode!;
        var account = Assert.Single(accounts.Accounts.Values);
        string[] typedVariants =
        [
            shown.ToLowerInvariant(),
            shown.Replace('-', ' '),
            shown.Replace("-", string.Empty, StringComparison.Ordinal),
            "  " + string.Join("\t", shown.Split('-')) + "  ",
            shown.Replace('-', '_'),
            shown.Replace('-', '.'),
        ];
        foreach (var typed in typedVariants)
        {
            Assert.True(
                (await hasher.VerifyAsync(
                    account.RecoveryCodeHash!,
                    RecoveryCodes.Normalize(typed),
                    ct)).Succeeded,
                $"typed variant '{typed}' did not verify");
        }

        // The stored hash is the canonical form, not the displayed hyphenated code.
        Assert.False((await hasher.VerifyAsync(account.RecoveryCodeHash!, shown, ct)).Succeeded);
    }

    [Fact]
    public void Undefined_registration_mode_is_rejected()
    {
        var store = new FakePersistenceStoreFactory(
            new FakeAccountRepository(),
            new FakeCharacterRepository(),
            new FakePartyRepository());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RegistrationService(store, new Argon2IdPasswordHasher(Fast), (RegistrationMode)99));
    }

    [Fact]
    public async Task A_globally_refused_attempt_does_not_spend_the_address_budget()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTime(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        var (service, _, _) = Create(RegistrationMode.Open, timeProvider: clock);

        for (var index = 0; index < RegistrationService.AttemptsPerMinute; index++)
        {
            var result = await service.RegisterAsync(
                $"hero{index}",
                "password-1",
                address: $"10.0.{index / 250}.{index % 250 + 1}",
                cancellationToken: ct);
            Assert.Equal(AccountError.None, result.Error);
        }

        // Global budget is exhausted; this address attempt must not consume its own budget.
        clock.Now = clock.Now.AddSeconds(30);
        Assert.Equal(
            AccountError.TooManyAttempts,
            (await service.RegisterAsync(
                "blocked", "password-1", address: "10.9.9.9", cancellationToken: ct)).Error);

        // The global window has reset, while the address window from the refused attempt would still be live.
        clock.Now = clock.Now.AddSeconds(31);
        for (var index = 0; index < RegistrationService.AttemptsPerAddressPerMinute; index++)
        {
            var result = await service.RegisterAsync(
                $"next{index}",
                "password-1",
                address: "10.9.9.9",
                cancellationToken: ct);
            Assert.Equal(AccountError.None, result.Error);
        }
    }

    [Fact]
    public void Server_options_resolve_modes_and_redact_invite_codes()
    {
        var invite = new ServerOptions
        {
            RegistrationMode = RegistrationMode.InviteOnly,
            InviteCode = "top-secret",
            InviteCodes = ["another-secret"],
        };

        Assert.Equal(RegistrationMode.InviteOnly, invite.ResolveRegistrationMode());
        Assert.Equal(["top-secret", "another-secret"], invite.ResolveInviteCodes());
        Assert.DoesNotContain("top-secret", invite.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("another-secret", invite.ToString(), StringComparison.Ordinal);

        var legacyClosed = new ServerOptions { OpenRegistration = false };
        Assert.Equal(RegistrationMode.Closed, legacyClosed.ResolveRegistrationMode());
    }

    private static (RegistrationService Service, FakeAccountRepository Accounts, Argon2IdPasswordHasher Hasher) Create(
        RegistrationMode mode,
        string? inviteCode = null,
        TimeProvider? timeProvider = null,
        RecordingLogger? logger = null)
    {
        var accounts = new FakeAccountRepository();
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = new RegistrationService(
            new FakePersistenceStoreFactory(accounts, new FakeCharacterRepository(), new FakePartyRepository()),
            hasher,
            mode,
            inviteCode is null ? null : [inviteCode],
            timeProvider,
            logger);
        return (service, accounts, hasher);
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CountingPasswordHasher : IPasswordHasher
    {
        public int HashCount { get; private set; }

        public string Scheme => "counting";

        public Task<string> HashAsync(string password, CancellationToken cancellationToken = default)
        {
            HashCount++;
            return Task.FromResult("hash");
        }

        public Task<PasswordVerificationResult> VerifyAsync(
            string encodedHash,
            string password,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PasswordVerificationResult.Failed);

        public Task VerifyDummyAsync(string password, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingLogger : ILogger<RegistrationService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
