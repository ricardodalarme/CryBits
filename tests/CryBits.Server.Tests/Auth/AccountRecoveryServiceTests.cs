using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Auth;
using CryBits.Server.Persistence;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Tests.Auth;

/// <summary>
/// Verifies recovery-code, email-seam and admin recovery, password changes, account deletion, rate
/// limits and log redaction.
/// </summary>
public sealed class AccountRecoveryServiceTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Recovery_code_issues_a_single_use_token_rotates_the_code_and_resets_the_password()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct);
        var originalCode = RecoveryCodes.Generate();
        await harness.SeedAccountAsync(ct, "alice", "password-1", recoveryCode: originalCode);

        // A typed variant with different case and separators still verifies against the normalized hash.
        var typed = "  " + originalCode.ToLowerInvariant().Replace('-', ' ') + "  ";
        var requested = await harness.Service.RequestPasswordResetAsync("alice", typed, cancellationToken: ct);

        Assert.True(requested.IsSuccess, Failure(requested));
        Assert.False(string.IsNullOrWhiteSpace(requested.Value.ResetToken));
        Assert.False(string.IsNullOrWhiteSpace(requested.Value.NewRecoveryCode));
        Assert.NotEqual(originalCode, requested.Value.NewRecoveryCode);
        Assert.DoesNotContain(requested.Value.ResetToken!, requested.Value.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(requested.Value.NewRecoveryCode!, requested.Value.ToString(), StringComparison.Ordinal);

        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.NotNull(stored.PasswordResetTokenHash);
        Assert.Equal(harness.Hasher.Scheme, stored.PasswordResetTokenScheme);
        Assert.NotNull(stored.PasswordResetTokenExpiresAt);
        Assert.NotEqual(requested.Value.ResetToken, stored.PasswordResetTokenHash);
        Assert.True((await harness.Hasher.VerifyAsync(
            stored.RecoveryCodeHash!,
            RecoveryCodes.Normalize(requested.Value.NewRecoveryCode!),
            ct)).Succeeded);

        // The old recovery code is spent immediately.
        Assert.Equal(
            RecoveryErrors.InvalidRecoveryCode,
            (await harness.Service.RequestPasswordResetAsync("alice", originalCode, cancellationToken: ct)).Error.Code);

        var reset = await harness.Service.ResetPasswordAsync(
            "alice",
            requested.Value.ResetToken!,
            "password-2",
            cancellationToken: ct);
        Assert.True(reset.IsSuccess, Failure(reset));

        var after = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.Null(after.PasswordResetTokenHash);
        Assert.Null(after.PasswordResetTokenScheme);
        Assert.Null(after.PasswordResetTokenExpiresAt);
        Assert.True((await harness.Hasher.VerifyAsync(after.PasswordHash, "password-2", ct)).Succeeded);
        Assert.False((await harness.Hasher.VerifyAsync(after.PasswordHash, "password-1", ct)).Succeeded);

        // A used token is refused.
        var reused = await harness.Service.ResetPasswordAsync(
            "alice",
            requested.Value.ResetToken!,
            "password-3",
            cancellationToken: ct);
        Assert.Equal(RecoveryErrors.InvalidResetToken, reused.Error.Code);

        // The rotated recovery code still works after the reset.
        var rotated = await harness.Service.RequestPasswordResetAsync(
            "alice",
            requested.Value.NewRecoveryCode,
            cancellationToken: ct);
        Assert.True(rotated.IsSuccess, Failure(rotated));
    }

    [Fact]
    public async Task An_expired_token_is_refused_after_it_matches()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct, lifetime: TimeSpan.FromMinutes(15));
        var code = RecoveryCodes.Generate();
        await harness.SeedAccountAsync(ct, "alice", "password-1", recoveryCode: code);

        var requested = await harness.Service.RequestPasswordResetAsync("alice", code, cancellationToken: ct);
        Assert.True(requested.IsSuccess, Failure(requested));

        harness.Clock.Now = Start.AddMinutes(15);
        var expired = await harness.Service.ResetPasswordAsync(
            "alice",
            requested.Value.ResetToken!,
            "password-2",
            cancellationToken: ct);

        Assert.Equal(RecoveryErrors.ResetTokenExpired, expired.Error.Code);
        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.True((await harness.Hasher.VerifyAsync(stored.PasswordHash, "password-1", ct)).Succeeded);

        // A wrong token on an expired account still reports the generic invalid-token error.
        var wrong = await harness.Service.ResetPasswordAsync(
            "alice",
            "not-the-token",
            "password-2",
            cancellationToken: ct);
        Assert.Equal(RecoveryErrors.InvalidResetToken, wrong.Error.Code);
    }

    [Fact]
    public async Task Unknown_account_and_wrong_recovery_code_share_the_same_error()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct);
        var code = RecoveryCodes.Generate();
        await harness.SeedAccountAsync(ct, "alice", "password-1", recoveryCode: code);

        var wrong = await harness.Service.RequestPasswordResetAsync(
            "alice",
            RecoveryCodes.Generate(),
            cancellationToken: ct);
        var missing = await harness.Service.RequestPasswordResetAsync(
            "nobody",
            RecoveryCodes.Generate(),
            cancellationToken: ct);
        var malformed = await harness.Service.RequestPasswordResetAsync(
            "alice",
            "too-short",
            cancellationToken: ct);

        Assert.Equal(RecoveryErrors.InvalidRecoveryCode, wrong.Error.Code);
        Assert.Equal(wrong.Error.Code, missing.Error.Code);
        Assert.Equal(wrong.Error.Code, malformed.Error.Code);
    }

    [Fact]
    public async Task Admin_issues_a_reset_token_that_sets_a_new_password()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct);
        await harness.SeedAccountAsync(ct, "alice", "password-1");

        var issued = await harness.Service.IssueAdminResetTokenAsync("ALICE", ct);
        Assert.True(issued.IsSuccess, Failure(issued));
        Assert.False(string.IsNullOrWhiteSpace(issued.Value.ResetToken));
        Assert.Equal(Start.Add(AccountRecoveryService.DefaultResetTokenLifetime), issued.Value.ExpiresAt);
        Assert.DoesNotContain(issued.Value.ResetToken, issued.Value.ToString(), StringComparison.Ordinal);

        var reset = await harness.Service.ResetPasswordAsync(
            "alice",
            issued.Value.ResetToken,
            "password-2",
            cancellationToken: ct);
        Assert.True(reset.IsSuccess, Failure(reset));

        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.True((await harness.Hasher.VerifyAsync(stored.PasswordHash, "password-2", ct)).Succeeded);

        var missing = await harness.Service.IssueAdminResetTokenAsync("nobody", ct);
        Assert.Equal(RecoveryErrors.AccountNotFound, missing.Error.Code);
    }

    [Fact]
    public async Task Email_seam_sends_a_token_and_does_not_reveal_account_existence()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailer = new RecordingMailer();
        var harness = await CreateAsync(ct, mailer: mailer);
        await harness.SeedAccountAsync(ct, "alice", "password-1", email: "alice@example.test");

        var existing = await harness.Service.RequestPasswordResetAsync("alice", null, cancellationToken: ct);
        Assert.True(existing.IsSuccess, Failure(existing));
        Assert.Null(existing.Value.ResetToken);
        Assert.Null(existing.Value.NewRecoveryCode);
        var message = Assert.Single(mailer.Sent);
        Assert.Equal("alice@example.test", message.Email);
        Assert.False(string.IsNullOrWhiteSpace(message.Token));

        var missing = await harness.Service.RequestPasswordResetAsync("nobody", null, cancellationToken: ct);
        Assert.True(missing.IsSuccess, Failure(missing));
        Assert.Null(missing.Value.ResetToken);
        Assert.Single(mailer.Sent);

        var reset = await harness.Service.ResetPasswordAsync(
            "alice",
            message.Token,
            "password-2",
            cancellationToken: ct);
        Assert.True(reset.IsSuccess, Failure(reset));
        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.True((await harness.Hasher.VerifyAsync(stored.PasswordHash, "password-2", ct)).Succeeded);

        // Without a configured mailer the request is refused without touching an account.
        var unconfigured = await CreateAsync(ct);
        await unconfigured.SeedAccountAsync(ct, "bob", "password-1", email: "bob@example.test");
        var refused = await unconfigured.Service.RequestPasswordResetAsync("bob", null, cancellationToken: ct);
        Assert.Equal(RecoveryErrors.EmailUnavailable, refused.Error.Code);
    }

    [Fact]
    public async Task Password_change_requires_the_current_password_and_ends_all_sessions()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct);
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1");

        var wrong = await harness.Service.ChangePasswordAsync(
            account.Id,
            "not-password-1",
            "password-2",
            cancellationToken: ct);
        Assert.Equal(RecoveryErrors.InvalidCurrentPassword, wrong.Error.Code);
        Assert.Equal(0, harness.Sessions.EndedCount);
        Assert.Empty(harness.Sessions.EndedAccounts);

        var changed = await harness.Service.ChangePasswordAsync(
            account.Id,
            "password-1",
            "password-2",
            cancellationToken: ct);
        Assert.True(changed.IsSuccess, Failure(changed));
        Assert.Equal(1, harness.Sessions.EndedCount);
        Assert.Equal(account.Id, Assert.Single(harness.Sessions.EndedAccounts));

        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.True((await harness.Hasher.VerifyAsync(stored.PasswordHash, "password-2", ct)).Succeeded);
        Assert.Null(stored.PasswordResetTokenHash);
    }

    [Fact]
    public async Task Account_deletion_removes_the_account_and_characters_and_ends_sessions()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct);
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1");
        var character = TestData.Character("Alice", accountId: account.Id);
        harness.Characters.Characters[character.Id] = character;

        var wrong = await harness.Service.DeleteAccountAsync(account.Id, "wrong", cancellationToken: ct);
        Assert.Equal(RecoveryErrors.InvalidCurrentPassword, wrong.Error.Code);
        Assert.Single(harness.Accounts.Accounts);
        Assert.Single(harness.Characters.Characters);
        Assert.Equal(0, harness.Sessions.EndedCount);

        var deleted = await harness.Service.DeleteAccountAsync(account.Id, "password-1", cancellationToken: ct);
        Assert.True(deleted.IsSuccess, Failure(deleted));
        Assert.Empty(harness.Accounts.Accounts);
        Assert.Empty(harness.Characters.Characters);
        Assert.Equal(account.Id, Assert.Single(harness.Sessions.EndedAccounts));
    }

    [Fact]
    public async Task Deletion_with_a_token_is_single_use_and_refuses_expired_tokens()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct, lifetime: TimeSpan.FromMinutes(5));
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1");
        var character = TestData.Character("Alice", accountId: account.Id);
        harness.Characters.Characters[character.Id] = character;

        var issued = await harness.Service.IssueAdminResetTokenAsync("alice", ct);
        Assert.True(issued.IsSuccess, Failure(issued));

        harness.Clock.Now = Start.AddMinutes(6);
        var expired = await harness.Service.DeleteAccountWithTokenAsync(
            "alice",
            issued.Value.ResetToken,
            cancellationToken: ct);
        Assert.Equal(RecoveryErrors.ResetTokenExpired, expired.Error.Code);
        Assert.Single(harness.Accounts.Accounts);

        var second = await harness.Service.IssueAdminResetTokenAsync("alice", ct);
        Assert.True(second.IsSuccess, Failure(second));
        var deleted = await harness.Service.DeleteAccountWithTokenAsync(
            "alice",
            second.Value.ResetToken,
            cancellationToken: ct);
        Assert.True(deleted.IsSuccess, Failure(deleted));
        Assert.Empty(harness.Accounts.Accounts);
        Assert.Empty(harness.Characters.Characters);

        var reused = await harness.Service.DeleteAccountWithTokenAsync(
            "alice",
            second.Value.ResetToken,
            cancellationToken: ct);
        Assert.Equal(RecoveryErrors.InvalidResetToken, reused.Error.Code);
    }

    [Fact]
    public async Task Recovery_requests_and_token_attempts_are_rate_limited()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct);
        var code = RecoveryCodes.Generate();
        await harness.SeedAccountAsync(ct, "alice", "password-1", recoveryCode: code);

        for (var index = 0; index < AccountRecoveryService.MaxResetRequestsPerNamePerMinute; index++)
        {
            var result = await harness.Service.RequestPasswordResetAsync("alice", code, cancellationToken: ct);
            Assert.True(result.IsSuccess, Failure(result));
            // Each successful request rotates the code; keep using the newest one.
            code = result.Value.NewRecoveryCode!;
        }

        var limited = await harness.Service.RequestPasswordResetAsync("alice", code, cancellationToken: ct);
        Assert.Equal(RecoveryErrors.TooManyAttempts, limited.Error.Code);

        harness.Clock.Now = Start.AddMinutes(1);
        var fresh = await harness.Service.RequestPasswordResetAsync("alice", code, cancellationToken: ct);
        Assert.True(fresh.IsSuccess, Failure(fresh));

        for (var index = 0; index < AccountRecoveryService.MaxVerificationsPerNamePerMinute; index++)
        {
            var wrong = await harness.Service.ResetPasswordAsync(
                "alice",
                $"wrong-{index}",
                "password-2",
                cancellationToken: ct);
            Assert.Equal(RecoveryErrors.InvalidResetToken, wrong.Error.Code);
        }

        var tokenLimited = await harness.Service.ResetPasswordAsync(
            "alice",
            fresh.Value.ResetToken!,
            "password-2",
            cancellationToken: ct);
        Assert.Equal(RecoveryErrors.TooManyAttempts, tokenLimited.Error.Code);
    }

    [Fact]
    public async Task Logs_never_contain_passwords_tokens_codes_or_email_addresses()
    {
        var ct = TestContext.Current.CancellationToken;
        var logger = new RecordingLogger();
        var harness = await CreateAsync(ct, logger: logger);
        var code = RecoveryCodes.Generate();
        await harness.SeedAccountAsync(ct, "alice", "password-1", recoveryCode: code, email: "alice@example.test");

        var requested = await harness.Service.RequestPasswordResetAsync("alice", code, cancellationToken: ct);
        Assert.True(requested.IsSuccess, Failure(requested));
        var resetToken = requested.Value.ResetToken!;
        var newCode = requested.Value.NewRecoveryCode!;
        Assert.True((await harness.Service.ResetPasswordAsync(
            "alice", resetToken, "password-2", cancellationToken: ct)).IsSuccess);

        var text = string.Join("\n", logger.Messages);
        Assert.DoesNotContain("password-1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("password-2", text, StringComparison.Ordinal);
        Assert.DoesNotContain(code, text, StringComparison.Ordinal);
        Assert.DoesNotContain(resetToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain(newCode, text, StringComparison.Ordinal);
        Assert.DoesNotContain("alice@example.test", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_requests_and_weak_passwords_are_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = await CreateAsync(ct);
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1");

        Assert.Equal(
            RecoveryErrors.InvalidRequest,
            (await harness.Service.RequestPasswordResetAsync(" ", "code", cancellationToken: ct)).Error.Code);
        Assert.Equal(
            RecoveryErrors.InvalidPassword,
            (await harness.Service.ResetPasswordAsync("alice", "token", "short", cancellationToken: ct)).Error.Code);
        Assert.Equal(
            RecoveryErrors.InvalidPassword,
            (await harness.Service.ChangePasswordAsync(account.Id, "password-1", "short", cancellationToken: ct)).Error.Code);
        Assert.Equal(
            RecoveryErrors.InvalidRequest,
            (await harness.Service.DeleteAccountAsync(Guid.Empty, "password-1", cancellationToken: ct)).Error.Code);
    }

    [Fact]
    public void Token_generation_is_opaque_and_normalizes_whitespace()
    {
        var first = RecoveryTokens.Generate();
        var second = RecoveryTokens.Generate();

        Assert.NotEqual(first, second);
        Assert.True(first.Length >= 40);
        Assert.DoesNotContain('+', first);
        Assert.DoesNotContain('/', first);
        Assert.Equal(first, RecoveryTokens.Normalize("  " + first + "  "));
        Assert.Equal(string.Empty, RecoveryTokens.Normalize(null));
        Assert.Equal(string.Empty, RecoveryTokens.Normalize(" "));
    }

    private static async Task<RecoveryHarness> CreateAsync(
        CancellationToken ct,
        TimeSpan? lifetime = null,
        IRecoveryMailer? mailer = null,
        ILogger<AccountRecoveryService>? logger = null)
    {
        var accounts = new FakeAccountRepository();
        var characters = new FakeCharacterRepository();
        var parties = new FakePartyRepository();
        var store = new FakePersistenceStoreFactory(accounts, characters, parties);
        var hasher = new Argon2IdPasswordHasher(Fast);
        var clock = new ManualTime(Start);
        var sessions = new RecordingSessionTerminator();
        var service = new AccountRecoveryService(
            store,
            hasher,
            sessions,
            mailer,
            clock,
            lifetime,
            logger);
        await Task.CompletedTask;
        return new RecoveryHarness(service, accounts, characters, hasher, clock, sessions);
    }

    private static string? Failure<T>(Result<T> result) =>
        result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null;

    private static string? Failure(Result result) =>
        result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null;

    private sealed class RecoveryHarness(
        AccountRecoveryService service,
        FakeAccountRepository accounts,
        FakeCharacterRepository characters,
        Argon2IdPasswordHasher hasher,
        ManualTime clock,
        RecordingSessionTerminator sessions)
    {
        public AccountRecoveryService Service { get; } = service;

        public FakeAccountRepository Accounts { get; } = accounts;

        public FakeCharacterRepository Characters { get; } = characters;

        public Argon2IdPasswordHasher Hasher { get; } = hasher;

        public ManualTime Clock { get; } = clock;

        public RecordingSessionTerminator Sessions { get; } = sessions;

        public async Task<AccountRecord> SeedAccountAsync(
            CancellationToken ct,
            string username,
            string password,
            string? recoveryCode = null,
            string? email = null)
        {
            var passwordHash = await Hasher.HashAsync(password, ct);
            var recoveryHash = recoveryCode is null
                ? null
                : await Hasher.HashAsync(RecoveryCodes.Normalize(recoveryCode), ct);
            var account = TestData.Account(
                username,
                passwordHash,
                Hasher.Scheme,
                recoveryCodeHash: recoveryHash,
                recoveryCodeScheme: recoveryHash is null ? null : Hasher.Scheme,
                email: email) with
            {
                Version = 0,
            };
            Accounts.Accounts[account.Id] = account;
            return account;
        }
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingSessionTerminator : IAccountSessionTerminator
    {
        public List<Guid> EndedAccounts { get; } = [];

        public int EndedCount => EndedAccounts.Count;

        public int EndSessions(Guid accountId)
        {
            EndedAccounts.Add(accountId);
            return 1;
        }
    }

    private sealed class RecordingMailer : IRecoveryMailer
    {
        public bool IsConfigured { get; set; } = true;

        public List<(string Email, string Username, string Token, DateTimeOffset ExpiresAt)> Sent { get; } = [];

        public Task SendPasswordResetAsync(
            string email,
            string username,
            string resetToken,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            Sent.Add((email, username, resetToken, expiresAt));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger : ILogger<AccountRecoveryService>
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
