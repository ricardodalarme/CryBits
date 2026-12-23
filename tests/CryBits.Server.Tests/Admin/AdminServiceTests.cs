using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Tests.Integration;

namespace CryBits.Server.Tests.Administration;

/// <summary>Verifies the administrative account recovery command.</summary>
public sealed class AdminServiceTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public async Task Reset_account_issues_a_single_use_token_the_player_can_use()
    {
        var ct = TestContext.Current.CancellationToken;
        var accounts = new FakeAccountRepository();
        var characters = new FakeCharacterRepository();
        var parties = new FakePartyRepository();
        var store = new FakePersistenceStoreFactory(accounts, characters, parties);
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account("alice", await hasher.HashAsync("password-1", ct), hasher.Scheme) with
        {
            Version = 0,
        };
        accounts.Accounts[account.Id] = account;
        var recovery = new AccountRecoveryService(store, hasher, new RecordingSessionTerminator());
        var admin = new AdminService(new FakeSessionManager(), new RecordingWorldRuntime(), recovery);

        var result = await admin.ExecuteAsync(
            new AdminCommand("reset-account", ["ALICE"]),
            ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.True(result.Value.Values.TryGetValue("resetToken", out var token));
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.True(result.Value.Values.ContainsKey("expiresAt"));
        Assert.DoesNotContain(token, result.Value.Message, StringComparison.Ordinal);

        var reset = await recovery.ResetPasswordAsync("alice", token, "password-2", cancellationToken: ct);
        Assert.True(reset.IsSuccess, reset.IsFailure ? reset.Error.Message : null);
        var stored = Assert.Single(accounts.Accounts.Values);
        Assert.True((await hasher.VerifyAsync(stored.PasswordHash, "password-2", ct)).Succeeded);

        var reused = await recovery.ResetPasswordAsync("alice", token, "password-3", cancellationToken: ct);
        Assert.Equal(RecoveryErrors.InvalidResetToken, reused.Error.Code);
    }

    [Fact]
    public async Task Reset_account_reports_bad_arguments_and_unknown_accounts()
    {
        var ct = TestContext.Current.CancellationToken;
        var accounts = new FakeAccountRepository();
        var store = new FakePersistenceStoreFactory(
            accounts,
            new FakeCharacterRepository(),
            new FakePartyRepository());
        var hasher = new Argon2IdPasswordHasher(Fast);
        var recovery = new AccountRecoveryService(store, hasher, new RecordingSessionTerminator());
        var admin = new AdminService(new FakeSessionManager(), new RecordingWorldRuntime(), recovery);

        var missingArgument = await admin.ExecuteAsync(new AdminCommand("reset-account", []), ct);
        Assert.True(missingArgument.IsFailure);
        Assert.Equal(AdminErrors.InvalidArguments, missingArgument.Error.Code);

        var unknown = await admin.ExecuteAsync(new AdminCommand("reset-account", ["nobody"]), ct);
        Assert.True(unknown.IsFailure);
        Assert.Equal(RecoveryErrors.AccountNotFound, unknown.Error.Code);

        var noRecovery = new AdminService(new FakeSessionManager(), new RecordingWorldRuntime());
        var unavailable = await noRecovery.ExecuteAsync(new AdminCommand("reset-account", ["alice"]), ct);
        Assert.True(unavailable.IsFailure);
        Assert.Equal(AdminErrors.InvalidArguments, unavailable.Error.Code);
    }

    private sealed class RecordingSessionTerminator : IAccountSessionTerminator
    {
        public int EndSessions(Guid accountId) => 0;
    }
}
