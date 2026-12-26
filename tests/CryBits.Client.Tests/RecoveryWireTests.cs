using CryBits.Client.Connection;
using CryBits.Client.Session;
using CryBits.Core.Hashing;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;

namespace CryBits.Client.Tests;

/// <summary>Verifies the client recovery, password change and deletion wire methods.</summary>
public sealed class RecoveryWireTests
{
    [Fact]
    public async Task Request_password_reset_sends_the_code_and_returns_the_token_and_new_code()
    {
        var ct = TestContext.Current.CancellationToken;
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(
            MessageIds.PasswordResetRequested,
            MessageChannel.Control,
            new PasswordResetRequested(0, "reset-token", "NEW1-NEW2-NEW3-NEW4"));

        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), factory);
        ClientPasswordResetRequest result = await session.Accounts.RequestPasswordResetAsync(
            "hero",
            "ABCD-EFGH-JKMN-PQRS",
            ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("reset-token", result.ResetToken);
        Assert.Equal("NEW1-NEW2-NEW3-NEW4", result.NewRecoveryCode);
        FakeClientConnection.SentFrame sent = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.RequestPasswordReset);
        Assert.True(MessageRegistry.TryRead(MessageIds.RequestPasswordReset, sent.Payload, out object? decoded));
        var request = Assert.IsType<RequestPasswordReset>(decoded);
        Assert.Equal("hero", request.Username);
        Assert.Equal("ABCD-EFGH-JKMN-PQRS", request.RecoveryCode);
        Assert.Equal(ClientSessionState.Disconnected, session.Session.State);
    }

    [Fact]
    public async Task Reset_password_reports_the_server_error()
    {
        var ct = TestContext.Current.CancellationToken;
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(
            MessageIds.AccountActionResult,
            MessageChannel.Control,
            new AccountActionResult((ushort)AccountError.ResetTokenExpired));

        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), factory);
        ClientCommandResult result = await session.Accounts.ResetPasswordAsync("hero", "old-token", "new-password", ct);

        Assert.False(result.Succeeded);
        Assert.Contains("expired", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            connection.Sends,
            frame => frame.MessageId == MessageIds.ResetPassword);
    }

    [Fact]
    public async Task Change_password_uses_the_authenticated_session_and_signs_out()
    {
        var ct = TestContext.Current.CancellationToken;
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResult());
        connection.Enqueue(
            MessageIds.AccountActionResult,
            MessageChannel.Control,
            new AccountActionResult(0));

        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), factory);
        Assert.True((await session.Accounts.LoginAsync("hero", "old-password", ct)).Succeeded);
        ClientCommandResult result = await session.Accounts.ChangePasswordAsync("old-password", "new-password", ct);

        Assert.True(result.Succeeded, result.Error);
        FakeClientConnection.SentFrame sent = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.ChangePassword);
        Assert.True(MessageRegistry.TryRead(MessageIds.ChangePassword, sent.Payload, out object? decoded));
        var change = Assert.IsType<ChangePassword>(decoded);
        Assert.Equal("old-password", change.CurrentPassword);
        Assert.Equal("new-password", change.NewPassword);
        Assert.Equal(ClientSessionState.Disconnected, session.Session.State);
    }

    [Fact]
    public async Task Delete_account_with_token_sends_the_token_before_login()
    {
        var ct = TestContext.Current.CancellationToken;
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(
            MessageIds.AccountActionResult,
            MessageChannel.Control,
            new AccountActionResult((ushort)AccountError.InvalidResetToken));

        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), factory);
        ClientCommandResult result = await session.Accounts.DeleteAccountWithTokenAsync("hero", "spent-token", ct);

        Assert.False(result.Succeeded);
        FakeClientConnection.SentFrame sent = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.DeleteAccountWithToken);
        Assert.True(MessageRegistry.TryRead(MessageIds.DeleteAccountWithToken, sent.Payload, out object? decoded));
        var delete = Assert.IsType<DeleteAccountWithToken>(decoded);
        Assert.Equal("hero", delete.Username);
        Assert.Equal("spent-token", delete.ResetToken);
    }

    [Fact]
    public void Client_password_reset_request_redacts_tokens()
    {
        var result = ClientPasswordResetRequest.Ok("reset-token", "ABCD-EFGH-JKMN-PQRS");

        var printed = result.ToString();

        Assert.DoesNotContain("reset-token", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("ABCD-EFGH-JKMN-PQRS", printed, StringComparison.Ordinal);
        Assert.Contains("ResetToken = ***", printed, StringComparison.Ordinal);
        Assert.Contains("NewRecoveryCode = ***", printed, StringComparison.Ordinal);
    }

    private static ServerHello ServerHello() => new(
        Guid.Parse("66666666-6666-6666-6666-666666666666"),
        30,
        30,
        ContentHash.FromUtf8("manifest"),
        0,
        (ulong)ProtocolCapabilities.Snapshots);

    private static AuthResult AuthResult()
    {
        var characters = new CryBits.Networking.Messages.CharacterSummary[8];
        for (var index = 0; index < characters.Length; index++)
        {
            characters[index] = new CryBits.Networking.Messages.CharacterSummary(
                Guid.Empty,
                string.Empty,
                Guid.Empty,
                0);
        }

        return new AuthResult(Guid.Parse("33333333-3333-3333-3333-333333333333"), [.. characters], 0);
    }
}
