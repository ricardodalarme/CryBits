using CryBits.Networking.Messages;
using CryBits.Persistence.Models;
using CryBits.Server.Auth;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Tests.Auth;

/// <summary>Verifies open and closed sign-up, name refusals, recovery material and attempt limits.</summary>
public sealed class RegistrationServiceTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public async Task Open_mode_creates_an_account_that_can_log_in()
    {
        var (service, accounts, hasher) = Create();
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
    public async Task Optional_recovery_email_is_stored_trimmed_and_can_be_left_blank()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, _) = Create();

        var withEmail = await service.RegisterAsync(
            "hero",
            "password-1",
            email: "  hero@example.test  ",
            cancellationToken: ct);
        var withoutEmail = await service.RegisterAsync("second", "password-2", cancellationToken: ct);

        Assert.Equal(AccountError.None, withEmail.Error);
        Assert.Equal(AccountError.None, withoutEmail.Error);
        Assert.Contains(accounts.Accounts.Values, account => account.UsernameNormalized == "HERO"
            && account.Email == "hero@example.test");
        Assert.Contains(accounts.Accounts.Values, account => account.UsernameNormalized == "SECOND"
            && account.Email is null);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("@example.test")]
    [InlineData("hero@")]
    [InlineData("hero@example")]
    [InlineData("two@@example.test")]
    [InlineData("hero name@example.test")]
    public async Task Invalid_recovery_email_is_refused_and_no_account_is_created(string email)
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, _) = Create();

        var result = await service.RegisterAsync("hero", "password-1", email: email, cancellationToken: ct);

        Assert.Equal(AccountError.InvalidEmail, result.Error);
        Assert.Null(result.RecoveryCode);
        Assert.Empty(accounts.Accounts);
    }

    [Fact]
    public async Task Closed_mode_refuses_every_registration()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, _) = Create(open: false);

        var result = await service.RegisterAsync("hero", "password-1", cancellationToken: ct);

        Assert.Equal(AccountError.RegistrationClosed, result.Error);
        Assert.Null(result.RecoveryCode);
        Assert.Empty(accounts.Accounts);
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
        var (service, accounts, _) = Create();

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
        var (service, accounts, _) = Create(logger: logger);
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
        var (service, _, _) = Create();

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
        var (service, _, _) = Create();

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
        var service = new RegistrationService(store, hasher);

        Assert.Equal(
            AccountError.NameReserved,
            (await service.RegisterAsync("admin", "password-1", cancellationToken: ct)).Error);
        Assert.Equal(0, hasher.HashCount);

        Assert.Equal(
            AccountError.None,
            (await service.RegisterAsync("hero", "password-1", cancellationToken: ct)).Error);
        Assert.Equal(2, hasher.HashCount);

        var open = new RegistrationService(store, hasher);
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
    public async Task Recovery_code_hash_verifies_normalized_typed_variants()
    {
        var ct = TestContext.Current.CancellationToken;
        var (service, accounts, hasher) = Create();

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
    public async Task A_globally_refused_attempt_does_not_spend_the_address_budget()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTime(new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero));
        var (service, _, _) = Create(timeProvider: clock);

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

    private static (RegistrationService Service, FakeAccountRepository Accounts, Argon2IdPasswordHasher Hasher) Create(
        bool open = true,
        TimeProvider? timeProvider = null,
        RecordingLogger? logger = null)
    {
        var accounts = new FakeAccountRepository();
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = new RegistrationService(
            new FakePersistenceStoreFactory(accounts, new FakeCharacterRepository(), new FakePartyRepository()),
            hasher,
            open,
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
