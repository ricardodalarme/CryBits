using CryBits.Networking.Messages;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Sessions;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Accounts are managed at the login endpoint; the game connection only takes its connect token. These pin what
/// that connection refuses and what an account change does to the sessions that are playing.
/// </summary>
public sealed class AccountChangeSessionTests
{
    [Fact]
    public async Task A_game_connection_without_a_connect_token_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var client = await harness.ConnectAnonymousClientAsync(ct);

        await harness.SendHandshakeAsync(client.Channel, MessageIds.ClientHello, harness.Hello(), ct);

        var reply = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.ProtocolError, reply.MessageId);
        await Wait.UntilAsync(() => client.Actor.State == SessionState.Closed, "the anonymous session to close");
        Assert.Equal(Guid.Empty, client.Actor.AccountId);
    }

    [Theory]
    [InlineData("authenticate")]
    [InlineData("register")]
    [InlineData("change-password")]
    public async Task Credentials_on_the_game_connection_are_refused(string message)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var client = await harness.ConnectClientAsync(ct);
        _ = await harness.SignInAsync(client.Channel, ct);

        await (
            message switch
            {
                "authenticate" => harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.Authenticate,
                    new Authenticate("alice", "secret", Guid.CreateVersion7()),
                    ct
                ),
                "register" => harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.Register,
                    new Register("hero", "password-1"),
                    ct
                ),
                _ => harness.SendHandshakeAsync(
                    client.Channel,
                    MessageIds.ChangePassword,
                    new ChangePassword("secret", "new-password"),
                    ct
                ),
            }
        );

        var reply = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.ProtocolError, reply.MessageId);
        await Wait.UntilAsync(() => client.Actor.State == SessionState.Closed, "the session to close");
        Assert.Single(harness.Accounts.Accounts);
    }

    [Fact]
    public async Task A_token_issued_before_a_password_change_publishes_no_session()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var client = await harness.ConnectClientAsync(ct);
        var changed = await CreateRecovery(harness)
            .ChangePasswordAsync(
                harness.Account.Id,
                OnlineServerHarness.Password,
                "new-password",
                cancellationToken: ct
            );
        Assert.True(changed.IsSuccess, changed.IsFailure ? changed.Error.Message : null);

        var auth = await harness.SignInAsync(client.Channel, ct);

        Assert.NotEqual((ushort)0, auth.ErrorCode);
        await Wait.UntilAsync(() => client.Actor.State == SessionState.Closed, "the superseded login to close");
        Assert.Equal(Guid.Empty, client.Actor.AccountId);
    }

    [Theory]
    [InlineData("change")]
    [InlineData("reset")]
    [InlineData("delete")]
    public async Task An_account_change_ends_every_session_of_the_account(string change)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        var recovery = CreateRecovery(harness);
        var first = await harness.ConnectClientAsync(ct);
        var second = await harness.ConnectClientAsync(ct);
        Assert.Equal((ushort)0, (await harness.SignInAsync(first.Channel, ct)).ErrorCode);
        Assert.Equal((ushort)0, (await harness.SignInAsync(second.Channel, ct)).ErrorCode);

        bool done;
        if (change == "change")
        {
            done = (
                await recovery.ChangePasswordAsync(
                    harness.Account.Id,
                    OnlineServerHarness.Password,
                    "new-password",
                    cancellationToken: ct
                )
            ).IsSuccess;
        }
        else if (change == "reset")
        {
            var issued = await recovery.IssueAdminResetTokenAsync(OnlineServerHarness.Username, ct);
            done = (
                await recovery.ResetPasswordAsync(
                    OnlineServerHarness.Username,
                    issued.Value.ResetToken,
                    "new-password",
                    cancellationToken: ct
                )
            ).IsSuccess;
        }
        else
        {
            done = (
                await recovery.DeleteAccountAsync(
                    harness.Account.Id,
                    OnlineServerHarness.Password,
                    cancellationToken: ct
                )
            ).IsSuccess;
        }

        Assert.True(done);
        await Wait.UntilAsync(
            () => first.Actor.State == SessionState.Closed && second.Actor.State == SessionState.Closed,
            "both sessions of the account to end"
        );
        Assert.Equal(SessionCloseReason.AccountSecurityChanged, first.Actor.CloseReason);
        Assert.Equal(SessionCloseReason.AccountSecurityChanged, second.Actor.CloseReason);
    }

    private static AccountRecoveryService CreateRecovery(OnlineServerHarness harness) =>
        new(harness.StoreFactory, harness.PasswordHasher, harness.Manager);
}
