using CryBits.Gameplay.Shared.Registration;
using CryBits.Contracts.Modules;
using CryBits.Core.Results;
using CryBits.Networking.Versioning;
using CryBits.Networking.Messages;
using CryBits.Networking.Handshake;
using CryBits.Server.Auth;
using CryBits.Server.Options;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Integration;

/// <summary>Verifies recovery, password change and account deletion over the control handshake.</summary>
public sealed class RecoveryHandshakeTests
{
    [Fact]
    public async Task A_player_recovers_with_a_code_and_signs_in_with_the_new_password()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var recovery = CreateRecovery(harness);
        harness.Recovery = recovery;
        var code = RecoveryCodes.Generate();
        var account = await SeedAccountAsync(harness, "recover", "old-password", recoveryCode: code, ct: ct);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        var requested = await RequestResetAsync(harness, client, "recover", code, ct);
        Assert.Equal(AccountError.None, (AccountError)requested.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(requested.ResetToken));
        Assert.False(string.IsNullOrWhiteSpace(requested.NewRecoveryCode));

        var reset = await SendAccountActionAsync(
            harness,
            client,
            MessageIds.ResetPassword,
            new ResetPassword("recover", requested.ResetToken, "new-password"),
            ct);
        Assert.Equal(AccountError.None, (AccountError)reset.ErrorCode);

        // A second use of the same token is refused.
        var reused = await SendAccountActionAsync(
            harness,
            client,
            MessageIds.ResetPassword,
            new ResetPassword("recover", requested.ResetToken, "third-password"),
            ct);
        Assert.Equal(AccountError.InvalidResetToken, (AccountError)reused.ErrorCode);

        // The new password authenticates on a fresh handshake.
        var fresh = await ConnectAtAuthenticateAsync(harness, ct);
        await harness.SendHandshakeAsync(
            fresh.Channel,
            MessageIds.Authenticate,
            new Authenticate("recover", "new-password", Guid.Parse("a0000000-0000-4000-8000-000000000009")),
            ct);
        var auth = await harness.ReadControlAsync(fresh.Channel, ct);
        Assert.Equal(MessageIds.AuthResult, auth.MessageId);
        var authResult = Assert.IsType<AuthResult>(auth.Payload);
        Assert.Equal((ushort)0, authResult.ErrorCode);
        Assert.Equal(account.Id, authResult.AccountId);
    }

    [Fact]
    public async Task Password_change_ends_every_session_of_the_account()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Recovery = CreateRecovery(harness);
        var first = await AuthenticatedClientAsync(harness, ct);
        var second = await AuthenticatedClientAsync(harness, ct);

        var changed = await SendAccountActionAsync(
            harness,
            first,
            MessageIds.ChangePassword,
            new ChangePassword(harness.Password, "new-password"),
            ct);

        Assert.Equal(AccountError.None, (AccountError)changed.ErrorCode);
        await Wait.UntilAsync(
            () => first.Actor.State == SessionState.Closed && second.Actor.State == SessionState.Closed,
            "both sessions of the account to end");
        Assert.Equal(SessionCloseReason.AccountSecurityChanged, first.Actor.CloseReason);
        Assert.Equal(SessionCloseReason.AccountSecurityChanged, second.Actor.CloseReason);

        var stored = Assert.Single(harness.Accounts.Accounts.Values);
        Assert.True((await harness.PasswordHasher.VerifyAsync(stored.PasswordHash, "new-password", ct)).Succeeded);
    }

    [Fact]
    public async Task Account_deletion_removes_characters_and_ends_sessions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Recovery = CreateRecovery(harness);
        var client = await AuthenticatedClientAsync(harness, ct);

        var deleted = await SendAccountActionAsync(
            harness,
            client,
            MessageIds.DeleteAccount,
            new DeleteAccount(harness.Password),
            ct);

        Assert.Equal(AccountError.None, (AccountError)deleted.ErrorCode);
        await Wait.UntilAsync(() => client.Actor.State == SessionState.Closed, "the deleted account's session to end");
        Assert.Empty(harness.Accounts.Accounts);
        Assert.Empty(harness.CharactersRepository.Characters);
    }

    [Fact]
    public async Task Password_reset_with_a_token_ends_every_existing_session()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Recovery = CreateRecovery(harness);
        var code = RecoveryCodes.Generate();
        await SeedAccountAsync(harness, "recover", "old-password", recoveryCode: code, ct: ct);
        var existing = await AuthenticatedClientAsync(harness, "recover", "old-password", ct);
        var requester = await ConnectAtAuthenticateAsync(harness, ct);

        var requested = await RequestResetAsync(harness, requester, "recover", code, ct);
        Assert.Equal(AccountError.None, (AccountError)requested.ErrorCode);
        var reset = await SendAccountActionAsync(
            harness,
            requester,
            MessageIds.ResetPassword,
            new ResetPassword("recover", requested.ResetToken, "new-password"),
            ct);
        Assert.Equal(AccountError.None, (AccountError)reset.ErrorCode);

        await Wait.UntilAsync(
            () => existing.Actor.State == SessionState.Closed,
            "the existing session of the reset account to end");
        Assert.Equal(SessionCloseReason.AccountSecurityChanged, existing.Actor.CloseReason);
    }

    [Fact]
    public async Task Account_deletion_with_a_token_is_refused_after_use()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var recovery = CreateRecovery(harness);
        harness.Recovery = recovery;
        await SeedAccountAsync(harness, "gone", "password-1", ct: ct);
        var existing = await AuthenticatedClientAsync(harness, "gone", "password-1", ct);
        var issued = await recovery.IssueAdminResetTokenAsync("gone", ct);
        Assert.True(issued.IsSuccess, issued.IsFailure ? issued.Error.Message : null);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        var deleted = await SendAccountActionAsync(
            harness,
            client,
            MessageIds.DeleteAccountWithToken,
            new DeleteAccountWithToken("gone", issued.Value.ResetToken),
            ct);
        Assert.Equal(AccountError.None, (AccountError)deleted.ErrorCode);
        Assert.DoesNotContain(harness.Accounts.Accounts.Values, account => account.UsernameNormalized == "GONE");

        await Wait.UntilAsync(
            () => existing.Actor.State == SessionState.Closed,
            "the existing session of the deleted account to end");
        Assert.Equal(SessionCloseReason.AccountSecurityChanged, existing.Actor.CloseReason);

        var reused = await SendAccountActionAsync(
            harness,
            client,
            MessageIds.DeleteAccountWithToken,
            new DeleteAccountWithToken("gone", issued.Value.ResetToken),
            ct);
        Assert.Equal(AccountError.InvalidResetToken, (AccountError)reused.ErrorCode);
    }

    [Fact]
    public async Task A_password_change_during_login_prevents_the_old_credentials_from_publishing_a_session()
    {
        var ct = TestContext.Current.CancellationToken;
        var authentication = new PausingAuthenticationService();
        await using var harness = new OnlineServerHarness(authentication: authentication);
        authentication.Inner = new AuthenticationService(harness.StoreFactory, harness.PasswordHasher);
        var recovery = CreateRecovery(harness);
        harness.Recovery = recovery;

        var client = await ConnectAtAuthenticateAsync(harness, ct);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.Authenticate,
            new Authenticate(harness.Username, harness.Password, Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            ct);
        await authentication.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var changed = await recovery.ChangePasswordAsync(
            harness.Account.Id,
            harness.Password,
            "new-password",
            cancellationToken: ct);
        Assert.True(changed.IsSuccess, changed.IsFailure ? changed.Error.Message : null);

        authentication.Release.TrySetResult();
        await Wait.UntilAsync(() => client.Actor.State == SessionState.Closed, "the superseded login to close");
        Assert.Equal(SessionCloseReason.AccountSecurityChanged, client.Actor.CloseReason);
        Assert.Equal(Guid.Empty, client.Actor.AccountId);

        var fresh = await ConnectAtAuthenticateAsync(harness, ct);
        await harness.SendHandshakeAsync(
            fresh.Channel,
            MessageIds.Authenticate,
            new Authenticate(harness.Username, "new-password", Guid.Parse("a0000000-0000-4000-8000-000000000002")),
            ct);
        var auth = await harness.ReadControlAsync(fresh.Channel, ct);
        Assert.Equal(MessageIds.AuthResult, auth.MessageId);
        var authResult = Assert.IsType<AuthResult>(auth.Payload);
        Assert.Equal((ushort)0, authResult.ErrorCode);
    }

    [Fact]
    public async Task Recovery_before_client_hello_or_after_login_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Recovery = CreateRecovery(harness);
        var client = await harness.ConnectClientAsync(ct);

        // Before ClientHello the handshake is not awaiting credentials.
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.RequestPasswordReset,
            new RequestPasswordReset("alice", "code"),
            ct);
        var error = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.ProtocolError, error.MessageId);

        var authenticated = await AuthenticatedClientAsync(harness, ct);
        await harness.SendHandshakeAsync(
            authenticated.Channel,
            MessageIds.RequestPasswordReset,
            new RequestPasswordReset("alice", "code"),
            ct);
        var afterLogin = await harness.ReadControlAsync(authenticated.Channel, ct);
        Assert.Equal(MessageIds.ProtocolError, afterLogin.MessageId);
    }

    private static AccountRecoveryService CreateRecovery(OnlineServerHarness harness) =>
        new(
            harness.StoreFactory,
            harness.PasswordHasher,
            harness.Manager,
            new RecordingMailer());

    private static async Task<CryBits.Persistence.Models.AccountRecord> SeedAccountAsync(
        OnlineServerHarness harness,
        string username,
        string password,
        string? recoveryCode = null,
        CancellationToken ct = default)
    {
        var passwordHash = await harness.PasswordHasher.HashAsync(password, ct);
        var recoveryHash = recoveryCode is null
            ? null
            : await harness.PasswordHasher.HashAsync(RecoveryCodes.Normalize(recoveryCode), ct);
        var account = TestData.Account(
            username,
            passwordHash,
            harness.PasswordHasher.Scheme,
            recoveryCodeHash: recoveryHash,
            recoveryCodeScheme: recoveryHash is null ? null : harness.PasswordHasher.Scheme,
            email: "player@example.test") with
        {
            Version = 0,
        };
        harness.Accounts.Accounts[account.Id] = account;
        return account;
    }

    private static async Task<OnlineServerHarness.OnlineClient> ConnectAtAuthenticateAsync(
        OnlineServerHarness harness,
        CancellationToken ct)
    {
        var client = await harness.ConnectClientAsync(ct);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.ClientHello,
            new ClientHello(
                new ProtocolVersion(1, 0),
                NetworkContract.HashFor(RpgShared.Model),
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            ct);
        var hello = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.ServerHello, hello.MessageId);
        return client;
    }

    private static Task<OnlineServerHarness.OnlineClient> AuthenticatedClientAsync(
        OnlineServerHarness harness,
        CancellationToken ct) =>
        AuthenticatedClientAsync(harness, harness.Username, harness.Password, ct);

    private static async Task<OnlineServerHarness.OnlineClient> AuthenticatedClientAsync(
        OnlineServerHarness harness,
        string username,
        string password,
        CancellationToken ct)
    {
        var client = await ConnectAtAuthenticateAsync(harness, ct);
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.Authenticate,
            new Authenticate(username, password, Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            ct);
        var auth = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.AuthResult, auth.MessageId);
        var result = Assert.IsType<AuthResult>(auth.Payload);
        Assert.Equal((ushort)0, result.ErrorCode);
        return client;
    }

    private static async Task<PasswordResetRequested> RequestResetAsync(
        OnlineServerHarness harness,
        OnlineServerHarness.OnlineClient client,
        string username,
        string recoveryCode,
        CancellationToken ct)
    {
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.RequestPasswordReset,
            new RequestPasswordReset(username, recoveryCode),
            ct);
        var response = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.PasswordResetRequested, response.MessageId);
        return Assert.IsType<PasswordResetRequested>(response.Payload);
    }

    private static async Task<AccountActionResult> SendAccountActionAsync<T>(
        OnlineServerHarness harness,
        OnlineServerHarness.OnlineClient client,
        ushort messageId,
        T request,
        CancellationToken ct)
        where T : struct
    {
        await harness.SendHandshakeAsync(client.Channel, messageId, request, ct);
        var response = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.AccountActionResult, response.MessageId);
        return Assert.IsType<AccountActionResult>(response.Payload);
    }

    private sealed class PausingAuthenticationService : IAuthenticationService
    {
        public IAuthenticationService? Inner { get; set; }

        public TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Result<AuthenticatedAccount>> AuthenticateAsync(
            string username,
            string password,
            string? address = null,
            CancellationToken cancellationToken = default)
        {
            var result = await Inner!
                .AuthenticateAsync(username, password, address, cancellationToken)
                .ConfigureAwait(false);
            if (result.IsSuccess)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
    }

    private sealed class RecordingMailer : IRecoveryMailer
    {
        public bool IsConfigured => true;

        public Task SendPasswordResetAsync(
            string email,
            string username,
            string resetToken,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
