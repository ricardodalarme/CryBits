using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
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
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1", recoveryCode: originalCode);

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
        Assert.Equal(account.Id, Assert.Single(harness.Sessions.EndedAccounts));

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
        Assert.Equal(account.Id, Assert.Single(harness.Sessions.EndedAccounts));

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
    public async Task Concurrent_reset_with_the_same_token_succeeds_once()
    {
        var ct = TestContext.Current.CancellationToken;
        BarrierAccountRepository? racing = null;
        var harness = await CreateAsync(
            ct,
            wrapAccounts: inner => racing = new BarrierAccountRepository(inner));
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1");
        var issued = await harness.Service.IssueAdminResetTokenAsync("alice", ct);
        Assert.True(issued.IsSuccess, Failure(issued));

        racing!.Arm();
        var first = harness.Service.ResetPasswordAsync(
            "alice",
            issued.Value.ResetToken,
            "password-2",
            cancellationToken: ct);
        var second = harness.Service.ResetPasswordAsync(
            "alice",
            issued.Value.ResetToken,
            "password-3",
            cancellationToken: ct);
        var results = await Task.WhenAll(first, second);

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        var loser = results.Single(result => result.IsFailure);
        Assert.Equal(RecoveryErrors.InvalidResetToken, loser.Error.Code);
        Assert.Equal(account.Id, Assert.Single(harness.Sessions.EndedAccounts));

        var winnerPassword = results[0].IsSuccess ? "password-2" : "password-3";
        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.True((await harness.Hasher.VerifyAsync(stored.PasswordHash, winnerPassword, ct)).Succeeded);
        Assert.Null(stored.PasswordResetTokenHash);
    }

    [Fact]
    public async Task Token_deletion_refuses_when_the_account_changed_after_verification()
    {
        var ct = TestContext.Current.CancellationToken;
        AdvancingAccountRepository? advancing = null;
        var harness = await CreateAsync(
            ct,
            wrapAccounts: inner => advancing = new AdvancingAccountRepository(inner));
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1");
        var issued = await harness.Service.IssueAdminResetTokenAsync("alice", ct);
        Assert.True(issued.IsSuccess, Failure(issued));

        advancing!.AdvanceAfterRead = true;
        var deleted = await harness.Service.DeleteAccountWithTokenAsync(
            "alice",
            issued.Value.ResetToken,
            cancellationToken: ct);

        Assert.Equal(RecoveryErrors.InvalidResetToken, deleted.Error.Code);
        Assert.Contains(account.Id, harness.Accounts.Accounts.Keys);
        Assert.Equal(0, harness.Sessions.EndedCount);
    }

    [Fact]
    public async Task Overlong_passwords_and_tokens_are_refused_before_hashing()
    {
        var ct = TestContext.Current.CancellationToken;
        var counting = new CountingPasswordHasher(new Argon2IdPasswordHasher(Fast));
        var harness = await CreateAsync(ct, hasher: counting);
        var account = await harness.SeedAccountAsync(ct, "alice", "password-1");
        counting.Reset();

        var overlongPassword = new string('p', NameRules.MaxPasswordLength + 1);
        var overlongToken = new string('t', AccountRecoveryService.MaxResetTokenLength + 1);

        Assert.Equal(
            RecoveryErrors.InvalidCurrentPassword,
            (await harness.Service.ChangePasswordAsync(
                account.Id,
                overlongPassword,
                "password-2",
                cancellationToken: ct)).Error.Code);
        Assert.Equal(
            RecoveryErrors.InvalidCurrentPassword,
            (await harness.Service.DeleteAccountAsync(account.Id, overlongPassword, cancellationToken: ct)).Error.Code);
        Assert.Equal(
            RecoveryErrors.InvalidResetToken,
            (await harness.Service.ResetPasswordAsync(
                "alice",
                overlongToken,
                "password-2",
                cancellationToken: ct)).Error.Code);
        Assert.Equal(
            RecoveryErrors.InvalidResetToken,
            (await harness.Service.DeleteAccountWithTokenAsync(
                "alice",
                overlongToken,
                cancellationToken: ct)).Error.Code);

        Assert.Equal(0, counting.HashCount);
        Assert.Equal(0, counting.VerifyCount);
        Assert.Equal(0, counting.DummyVerifyCount);
    }

    [Fact]
    public async Task Email_reset_mail_failure_returns_generic_success_and_clears_the_token()
    {
        var ct = TestContext.Current.CancellationToken;
        var logger = new RecordingLogger();
        var mailer = new FailingMailer();
        var harness = await CreateAsync(ct, mailer: mailer, logger: logger);
        await harness.SeedAccountAsync(ct, "alice", "password-1", email: "alice@example.test");

        var existing = await harness.Service.RequestPasswordResetAsync("alice", null, cancellationToken: ct);
        var missing = await harness.Service.RequestPasswordResetAsync("nobody", null, cancellationToken: ct);

        Assert.True(existing.IsSuccess, Failure(existing));
        Assert.True(missing.IsSuccess, Failure(missing));
        Assert.Null(existing.Value.ResetToken);
        Assert.Null(existing.Value.NewRecoveryCode);
        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.Null(stored.PasswordResetTokenHash);
        Assert.Null(stored.PasswordResetTokenScheme);
        Assert.Null(stored.PasswordResetTokenExpiresAt);
        Assert.False(string.IsNullOrWhiteSpace(mailer.LastToken));

        var text = string.Join("\n", logger.Messages);
        Assert.Contains("failed", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alice@example.test", text, StringComparison.Ordinal);
        Assert.DoesNotContain(mailer.LastToken!, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Email_reset_does_the_same_hashing_work_for_unknown_and_emailless_accounts()
    {
        var ct = TestContext.Current.CancellationToken;
        var counting = new CountingPasswordHasher(new Argon2IdPasswordHasher(Fast));
        var mailer = new RecordingMailer();
        var harness = await CreateAsync(ct, mailer: mailer, hasher: counting);
        await harness.SeedAccountAsync(ct, "alice", "password-1", email: "alice@example.test");
        await harness.SeedAccountAsync(ct, "bob", "password-1");
        counting.Reset();

        Assert.True((await harness.Service.RequestPasswordResetAsync("nobody", null, cancellationToken: ct)).IsSuccess);
        var afterUnknown = counting.HashCount;
        Assert.True((await harness.Service.RequestPasswordResetAsync("bob", null, cancellationToken: ct)).IsSuccess);
        var afterNoEmail = counting.HashCount;
        Assert.True((await harness.Service.RequestPasswordResetAsync("alice", null, cancellationToken: ct)).IsSuccess);
        var afterKnown = counting.HashCount;

        Assert.Equal(1, afterUnknown);
        Assert.Equal(2, afterNoEmail);
        Assert.Equal(3, afterKnown);
        Assert.Single(mailer.Sent);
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
        ILogger<AccountRecoveryService>? logger = null,
        IPasswordHasher? hasher = null,
        Func<FakeAccountRepository, IAccountRepository>? wrapAccounts = null)
    {
        var accounts = new FakeAccountRepository();
        var characters = new FakeCharacterRepository();
        accounts.Characters = characters;
        var parties = new FakePartyRepository();
        var repository = wrapAccounts is null ? accounts : wrapAccounts(accounts);
        var store = new FakePersistenceStoreFactory(repository, characters, parties);
        var actualHasher = hasher ?? new Argon2IdPasswordHasher(Fast);
        var clock = new ManualTime(Start);
        var sessions = new RecordingSessionTerminator();
        var service = new AccountRecoveryService(
            store,
            actualHasher,
            sessions,
            mailer,
            clock,
            lifetime,
            logger);
        await Task.CompletedTask;
        return new RecoveryHarness(service, accounts, characters, actualHasher, clock, sessions);
    }

    private static string? Failure<T>(Result<T> result) =>
        result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null;

    private static string? Failure(Result result) =>
        result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null;

    private sealed class RecoveryHarness(
        AccountRecoveryService service,
        FakeAccountRepository accounts,
        FakeCharacterRepository characters,
        IPasswordHasher hasher,
        ManualTime clock,
        RecordingSessionTerminator sessions)
    {
        public AccountRecoveryService Service { get; } = service;

        public FakeAccountRepository Accounts { get; } = accounts;

        public FakeCharacterRepository Characters { get; } = characters;

        public IPasswordHasher Hasher { get; } = hasher;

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

        public int EndSessions(Guid accountId, long credentialVersion)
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

    private sealed class FailingMailer : IRecoveryMailer
    {
        public bool IsConfigured => true;

        public string? LastToken { get; private set; }

        public Task SendPasswordResetAsync(
            string email,
            string username,
            string resetToken,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            LastToken = resetToken;
            throw new InvalidOperationException("The mail transport is down.");
        }
    }

    private sealed class CountingPasswordHasher(IPasswordHasher inner) : IPasswordHasher
    {
        public string Scheme => inner.Scheme;

        public int HashCount { get; private set; }

        public int VerifyCount { get; private set; }

        public int DummyVerifyCount { get; private set; }

        public void Reset()
        {
            HashCount = 0;
            VerifyCount = 0;
            DummyVerifyCount = 0;
        }

        public Task<string> HashAsync(string password, CancellationToken cancellationToken = default)
        {
            HashCount++;
            return inner.HashAsync(password, cancellationToken);
        }

        public Task<PasswordVerificationResult> VerifyAsync(
            string encodedHash,
            string password,
            CancellationToken cancellationToken = default)
        {
            VerifyCount++;
            return inner.VerifyAsync(encodedHash, password, cancellationToken);
        }

        public Task VerifyDummyAsync(string password, CancellationToken cancellationToken = default)
        {
            DummyVerifyCount++;
            return inner.VerifyDummyAsync(password, cancellationToken);
        }
    }

    private sealed class BarrierAccountRepository(FakeAccountRepository inner) : IAccountRepository
    {
        private TaskCompletionSource? _barrier;
        private int _readers;

        public void Arm()
        {
            _barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _readers = 0;
        }

        public async Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
            string usernameNormalized,
            CancellationToken cancellationToken = default)
        {
            var result = await inner.FindByNormalizedUsernameAsync(usernameNormalized, cancellationToken)
                .ConfigureAwait(false);
            var barrier = _barrier;
            if (barrier is not null && Interlocked.Increment(ref _readers) <= 2)
            {
                if (Volatile.Read(ref _readers) == 2)
                {
                    barrier.TrySetResult();
                }
                else
                {
                    await barrier.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            return result;
        }

        public Task<Result<AccountRecord>> GetAsync(Guid accountId, CancellationToken cancellationToken = default) =>
            inner.GetAsync(accountId, cancellationToken);

        public Task<Result<AccountRecord>> CreateAsync(
            AccountRecord account,
            CancellationToken cancellationToken = default) =>
            inner.CreateAsync(account, cancellationToken);

        public Task<Result<AccountRecord>> UpdateAsync(
            AccountRecord account,
            long expectedVersion,
            CancellationToken cancellationToken = default) =>
            inner.UpdateAsync(account, expectedVersion, cancellationToken);

        public Task<Result> DeleteAsync(
            Guid accountId,
            long expectedVersion,
            CancellationToken cancellationToken = default) =>
            inner.DeleteAsync(accountId, expectedVersion, cancellationToken);
    }

    private sealed class AdvancingAccountRepository(FakeAccountRepository inner) : IAccountRepository
    {
        public bool AdvanceAfterRead { get; set; }

        public async Task<Result<AccountRecord>> FindByNormalizedUsernameAsync(
            string usernameNormalized,
            CancellationToken cancellationToken = default)
        {
            var result = await inner.FindByNormalizedUsernameAsync(usernameNormalized, cancellationToken)
                .ConfigureAwait(false);
            if (AdvanceAfterRead && result.IsSuccess)
            {
                AdvanceAfterRead = false;
                var current = result.Value;
                await inner.UpdateAsync(
                        current with { UpdatedAt = current.UpdatedAt.AddMinutes(1) },
                        current.Version,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            return result;
        }

        public Task<Result<AccountRecord>> GetAsync(Guid accountId, CancellationToken cancellationToken = default) =>
            inner.GetAsync(accountId, cancellationToken);

        public Task<Result<AccountRecord>> CreateAsync(
            AccountRecord account,
            CancellationToken cancellationToken = default) =>
            inner.CreateAsync(account, cancellationToken);

        public Task<Result<AccountRecord>> UpdateAsync(
            AccountRecord account,
            long expectedVersion,
            CancellationToken cancellationToken = default) =>
            inner.UpdateAsync(account, expectedVersion, cancellationToken);

        public Task<Result> DeleteAsync(
            Guid accountId,
            long expectedVersion,
            CancellationToken cancellationToken = default) =>
            inner.DeleteAsync(accountId, expectedVersion, cancellationToken);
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
