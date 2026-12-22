using CryBits.Networking.Versioning;
using CryBits.Networking.Messages;
using CryBits.Networking.Handshake;
using CryBits.Server.Auth;
using CryBits.Server.Options;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Integration;

/// <summary>Verifies sign-up over the session handshake for every registration mode.</summary>
public sealed class RegistrationHandshakeTests
{
    [Fact]
    public async Task A_new_player_signs_up_and_logs_in_in_open_mode()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Registration = new RegistrationService(
            harness.StoreFactory,
            harness.PasswordHasher,
            RegistrationMode.Open);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        var result = await RegisterAsync(harness, client, "new_player", "password-1", ct);

        Assert.Equal(AccountError.None, (AccountError)result.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(result.RecoveryCode));
        Assert.Contains(
            harness.Accounts.Accounts.Values,
            account => account.UsernameNormalized == "NEW_PLAYER"
                && account.RecoveryCodeHash is not null
                && !string.Equals(account.RecoveryCodeHash, result.RecoveryCode, StringComparison.Ordinal));

        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.Authenticate,
            new Authenticate("new_player", "password-1", Guid.Parse("a0000000-0000-4000-8000-000000000002")),
            ct);
        var auth = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.AuthResult, auth.MessageId);
        var authResult = Assert.IsType<AuthResult>(auth.Payload);
        Assert.Equal((ushort)0, authResult.ErrorCode);
        Assert.NotEqual(Guid.Empty, authResult.AccountId);
    }

    [Fact]
    public async Task Recovery_code_is_returned_only_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Registration = new RegistrationService(
            harness.StoreFactory,
            harness.PasswordHasher,
            RegistrationMode.Open);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        var first = await RegisterAsync(harness, client, "hero", "password-1", ct);
        var second = await RegisterAsync(harness, client, "HERO", "password-2", ct);

        Assert.Equal(AccountError.None, (AccountError)first.ErrorCode);
        Assert.False(string.IsNullOrEmpty(first.RecoveryCode));
        Assert.Equal(AccountError.NameTaken, (AccountError)second.ErrorCode);
        Assert.Equal(string.Empty, second.RecoveryCode);
    }

    [Fact]
    public async Task Bad_names_return_their_explicit_errors_over_the_handshake()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Registration = new RegistrationService(
            harness.StoreFactory,
            harness.PasswordHasher,
            RegistrationMode.Open);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        Assert.Equal(
            AccountError.NameTooShort,
            (AccountError)(await RegisterAsync(harness, client, "ab", "password-1", ct)).ErrorCode);
        Assert.Equal(
            AccountError.NameReserved,
            (AccountError)(await RegisterAsync(harness, client, "admin", "password-1", ct)).ErrorCode);
        Assert.Equal(
            AccountError.NameLooksLikeAnother,
            (AccountError)(await RegisterAsync(harness, client, "adm1n", "password-1", ct)).ErrorCode);
    }

    [Fact]
    public async Task Closed_mode_refuses_registration_over_the_handshake()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Registration = new RegistrationService(
            harness.StoreFactory,
            harness.PasswordHasher,
            RegistrationMode.Closed);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        var result = await RegisterAsync(harness, client, "hero", "password-1", ct);

        Assert.Equal(AccountError.RegistrationClosed, (AccountError)result.ErrorCode);
        Assert.Equal(string.Empty, result.RecoveryCode);
    }

    [Fact]
    public async Task Invite_only_accepts_the_right_code_and_refuses_wrong_or_missing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Registration = new RegistrationService(
            harness.StoreFactory,
            harness.PasswordHasher,
            RegistrationMode.InviteOnly,
            ["join-us"]);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        Assert.Equal(
            AccountError.InviteCodeRequired,
            (AccountError)(await RegisterAsync(harness, client, "hero", "password-1", ct)).ErrorCode);
        Assert.Equal(
            AccountError.InviteCodeInvalid,
            (AccountError)(await RegisterAsync(
                harness, client, "hero", "password-1", ct, inviteCode: "nope")).ErrorCode);
        var accepted = await RegisterAsync(
            harness, client, "hero", "password-1", ct, inviteCode: "join-us");
        Assert.Equal(AccountError.None, (AccountError)accepted.ErrorCode);
        Assert.False(string.IsNullOrEmpty(accepted.RecoveryCode));
    }

    [Fact]
    public async Task One_session_can_try_registration_five_times()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = new OnlineServerHarness();
        harness.Registration = new RegistrationService(
            harness.StoreFactory,
            harness.PasswordHasher,
            RegistrationMode.Open);
        var client = await ConnectAtAuthenticateAsync(harness, ct);

        for (var index = 0; index < 5; index++)
        {
            var result = await RegisterAsync(harness, client, $"hero{index}", "password-1", ct);
            Assert.Equal(AccountError.None, (AccountError)result.ErrorCode);
        }

        var limited = await RegisterAsync(harness, client, "hero_extra", "password-1", ct);
        Assert.Equal(AccountError.TooManyAttempts, (AccountError)limited.ErrorCode);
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
                NetworkContract.Hash,
                "crybits-test-client",
                harness.Content.Revision.Value,
                (ulong)ProtocolCapabilities.Snapshots),
            ct);
        var hello = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.ServerHello, hello.MessageId);
        return client;
    }

    private static async Task<RegisterResult> RegisterAsync(
        OnlineServerHarness harness,
        OnlineServerHarness.OnlineClient client,
        string username,
        string password,
        CancellationToken ct,
        string inviteCode = "")
    {
        await harness.SendHandshakeAsync(
            client.Channel,
            MessageIds.Register,
            new Register(username, password, inviteCode),
            ct);
        var response = await harness.ReadControlAsync(client.Channel, ct);
        Assert.Equal(MessageIds.RegisterResult, response.MessageId);
        return Assert.IsType<RegisterResult>(response.Payload);
    }
}
