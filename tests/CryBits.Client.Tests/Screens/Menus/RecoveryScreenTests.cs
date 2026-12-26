using CryBits.Client;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Menus;

/// <summary>The recover and account screens: recovery by code, email, password change and deletion.</summary>
public sealed class RecoveryScreenTests
{
    [Fact]
    public void Recover_and_account_screens_validate_inputs_before_calling_the_server()
    {
        ScreenList screens = Screens(HostTestKit.Session(HostTestKit.OnlineOptions()));

        screens.Bindings.Actions["client.show_recover"]();
        Assert.Equal("Recover", screens.Get<MenusWindow>().Screen);

        screens.Get<MenusWindow>().RecoveryInputs = () => ("ab", string.Empty, "new-password", "new-password");
        screens.Bindings.Actions["client.recover"]();
        Assert.Contains("user name", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);

        screens.Get<MenusWindow>().RecoveryInputs = () => ("hero", string.Empty, "short", "short");
        screens.Bindings.Actions["client.recover"]();
        Assert.Contains("8 or more", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);

        screens.Get<MenusWindow>().RecoveryInputs = () => ("hero", string.Empty, "new-password", "other-password");
        screens.Bindings.Actions["client.recover"]();
        Assert.Contains("not the same", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);

        screens.Bindings.Actions["client.show_account"]();
        Assert.Equal("Account", screens.Get<MenusWindow>().Screen);

        screens.Get<MenusWindow>().ChangePasswordInputs = () => (string.Empty, "new-password", "new-password");
        screens.Bindings.Actions["client.change_password"]();
        Assert.Contains("current password", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);

        screens.Get<MenusWindow>().ChangePasswordInputs = () => ("old-password", "short", "short");
        screens.Bindings.Actions["client.change_password"]();
        Assert.Contains("8 or more", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);

        screens.Get<MenusWindow>().ChangePasswordInputs = () => ("old-password", "new-password", "other-password");
        screens.Bindings.Actions["client.change_password"]();
        Assert.Contains("not the same", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);

        screens.Get<MenusWindow>().DeleteAccountPassword = () => string.Empty;
        screens.Bindings.Actions["client.delete_account"]();
        Assert.Contains("password first", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_sign_in_that_fails_after_registering_still_shows_the_recovery_code()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(MessageIds.RegisterResult, MessageChannel.Control, new RegisterResult(0, "CODE-1"));

        // No second connection is scripted, so signing in cannot connect.
        ScreenList screens = Screens(HostTestKit.Session(HostTestKit.OnlineOptions(), factory));
        screens.Get<MenusWindow>().Credentials = () => ("hero", "password-1");
        screens.Get<MenusWindow>().ConfirmPassword = () => "password-1";
        screens.Bindings.Actions["client.show_register"]();
        screens.Bindings.Actions["client.register"]();

        await PumpUntilAsync(
            screens,
            () => screens.Get<MenusWindow>().Screen == "Login" && screens.Get<MenusWindow>().Status.Contains("CODE-1", StringComparison.Ordinal),
            "the recovery code was lost");
    }

    [Fact]
    public async Task Register_screen_validates_sends_an_optional_recovery_email_and_signs_in()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(MessageIds.RegisterResult, MessageChannel.Control, new RegisterResult(0, "CODE-1"));
        FakeClientConnection signIn = factory.Enqueue();
        signIn.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        signIn.Enqueue(MessageIds.AuthResult, MessageChannel.Control, NoCharacters());

        ScreenList screens = Screens(HostTestKit.Session(HostTestKit.OnlineOptions(), factory));
        screens.Get<MenusWindow>().Credentials = () => ("hero", "password-1");
        screens.Get<MenusWindow>().ConfirmPassword = () => "password-1";
        screens.Bindings.Actions["client.show_register"]();
        screens.Get<MenusWindow>().RegistrationEmail = () => "hero@";
        screens.Bindings.Actions["client.register"]();
        Assert.Contains("valid email", screens.Get<MenusWindow>().Status, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Register", screens.Get<MenusWindow>().Screen);
        Assert.Empty(connection.Sends);

        screens.Get<MenusWindow>().RegistrationEmail = () => " hero@example.test ";
        screens.Bindings.Actions["client.register"]();
        await PumpUntilAsync(
            screens,
            () => screens.Get<MenusWindow>().Screen == "Characters" && screens.Get<MenusWindow>().Status.Contains("CODE-1", StringComparison.Ordinal),
            "the new account never reached character selection");

        FakeClientConnection.SentFrame sent = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.Register);
        Assert.True(MessageRegistry.TryRead(MessageIds.Register, sent.Payload, out object? decoded));
        var register = Assert.IsType<Register>(decoded);
        Assert.Equal("hero", register.Username);
        Assert.Equal("password-1", register.Password);
        Assert.Equal("hero@example.test", register.Email);
    }

    [Fact]
    public async Task Recover_with_a_code_requests_a_reset_and_sets_the_new_password()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection requestConnection = factory.Enqueue();
        requestConnection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        requestConnection.Enqueue(
            MessageIds.PasswordResetRequested,
            MessageChannel.Control,
            new PasswordResetRequested(0, "reset-token", "NEW1-NEW2-NEW3-NEW4"));
        FakeClientConnection resetConnection = factory.Enqueue();
        resetConnection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        resetConnection.Enqueue(MessageIds.AccountActionResult, MessageChannel.Control, new AccountActionResult(0));

        ScreenList screens = Screens(HostTestKit.Session(HostTestKit.OnlineOptions(), factory));
        screens.Get<MenusWindow>().RecoveryInputs = () => ("hero", "ABCD-EFGH-JKMN-PQRS", "new-password", "new-password");
        screens.Bindings.Actions["client.show_recover"]();
        screens.Bindings.Actions["client.recover"]();

        await PumpUntilAsync(
            screens,
            () => screens.Get<MenusWindow>().Screen == "Login" && screens.Get<MenusWindow>().Status.Contains("NEW1-NEW2-NEW3-NEW4", StringComparison.Ordinal),
            "the recovery never finished");

        Assert.Contains("Password reset", screens.Get<MenusWindow>().Status, StringComparison.Ordinal);
        FakeClientConnection.SentFrame request = Assert.Single(
            requestConnection.Sends,
            frame => frame.MessageId == MessageIds.RequestPasswordReset);
        Assert.True(MessageRegistry.TryRead(MessageIds.RequestPasswordReset, request.Payload, out object? decodedRequest));
        var resetRequest = Assert.IsType<RequestPasswordReset>(decodedRequest);
        Assert.Equal("hero", resetRequest.Username);
        Assert.Equal("ABCD-EFGH-JKMN-PQRS", resetRequest.RecoveryCode);

        FakeClientConnection.SentFrame reset = Assert.Single(
            resetConnection.Sends,
            frame => frame.MessageId == MessageIds.ResetPassword);
        Assert.True(MessageRegistry.TryRead(MessageIds.ResetPassword, reset.Payload, out object? decodedReset));
        var resetCommand = Assert.IsType<ResetPassword>(decodedReset);
        Assert.Equal("hero", resetCommand.Username);
        Assert.Equal("reset-token", resetCommand.ResetToken);
        Assert.Equal("new-password", resetCommand.NewPassword);
    }

    [Fact]
    public async Task Recover_with_an_empty_code_uses_email_recovery_and_stays_on_the_screen()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(
            MessageIds.PasswordResetRequested,
            MessageChannel.Control,
            new PasswordResetRequested(0));

        ScreenList screens = Screens(HostTestKit.Session(HostTestKit.OnlineOptions(), factory));
        screens.Get<MenusWindow>().RecoveryInputs = () => ("hero", string.Empty, "new-password", "new-password");
        screens.Bindings.Actions["client.show_recover"]();
        screens.Bindings.Actions["client.recover"]();

        await PumpUntilAsync(
            screens,
            () => screens.Get<MenusWindow>().Status.Contains("email", StringComparison.OrdinalIgnoreCase)
                && screens.Get<MenusWindow>().Status.Contains("sent", StringComparison.OrdinalIgnoreCase),
            "the email recovery message never appeared");

        Assert.Equal("Recover", screens.Get<MenusWindow>().Screen);
        FakeClientConnection.SentFrame request = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.RequestPasswordReset);
        Assert.True(MessageRegistry.TryRead(MessageIds.RequestPasswordReset, request.Payload, out object? decoded));
        var resetRequest = Assert.IsType<RequestPasswordReset>(decoded);
        Assert.Equal(string.Empty, resetRequest.RecoveryCode);
    }

    [Fact]
    public async Task Change_password_screen_sends_the_change_and_returns_to_login()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResult());
        connection.Enqueue(MessageIds.AccountActionResult, MessageChannel.Control, new AccountActionResult(0));

        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), factory);
        Assert.True((await session.Accounts.LoginAsync("hero", "old-password", TestContext.Current.CancellationToken)).Succeeded);
        ScreenList screens = Screens(session);
        screens.Get<MenusWindow>().ChangePasswordInputs = () => ("old-password", "new-password", "new-password");
        screens.Bindings.Actions["client.show_account"]();
        screens.Bindings.Actions["client.change_password"]();

        await PumpUntilAsync(
            screens,
            () => screens.Get<MenusWindow>().Screen == "Login" && screens.Get<MenusWindow>().Status.Contains("Password changed", StringComparison.Ordinal),
            "the password change never finished");

        FakeClientConnection.SentFrame sent = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.ChangePassword);
        Assert.True(MessageRegistry.TryRead(MessageIds.ChangePassword, sent.Payload, out object? decoded));
        var change = Assert.IsType<ChangePassword>(decoded);
        Assert.Equal("old-password", change.CurrentPassword);
        Assert.Equal("new-password", change.NewPassword);
    }

    [Fact]
    public async Task Delete_account_needs_a_second_press_and_returns_to_login()
    {
        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResult());
        connection.Enqueue(MessageIds.AccountActionResult, MessageChannel.Control, new AccountActionResult(0));

        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), factory);
        Assert.True((await session.Accounts.LoginAsync("hero", "secret-password", TestContext.Current.CancellationToken)).Succeeded);
        ScreenList screens = Screens(session);
        screens.Get<MenusWindow>().DeleteAccountPassword = () => "secret-password";
        screens.Bindings.Actions["client.show_account"]();

        screens.Bindings.Actions["client.delete_account"]();
        Assert.Contains("Delete account again", screens.Get<MenusWindow>().Status, StringComparison.Ordinal);
        Assert.DoesNotContain(connection.Sends, frame => frame.MessageId == MessageIds.DeleteAccount);

        screens.Bindings.Actions["client.delete_account"]();
        await PumpUntilAsync(
            screens,
            () => screens.Get<MenusWindow>().Screen == "Login" && screens.Get<MenusWindow>().Status.Contains("deleted", StringComparison.OrdinalIgnoreCase),
            "the account deletion never finished");

        FakeClientConnection.SentFrame sent = Assert.Single(
            connection.Sends,
            frame => frame.MessageId == MessageIds.DeleteAccount);
        Assert.True(MessageRegistry.TryRead(MessageIds.DeleteAccount, sent.Payload, out object? decoded));
        var delete = Assert.IsType<DeleteAccount>(decoded);
        Assert.Equal("secret-password", delete.Password);
    }

    private static ScreenList Screens(LiveClientSession session)
    {
        var world = new ReplicaWorld();
        return new ScreenList(
            session,
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer(),
            () => ContentSnapshot.Empty);
    }

    private static async Task PumpUntilAsync(ScreenList screens, Func<bool> condition, string detail)
    {
        long deadline = TimeProvider.System.GetTimestamp()
            + (long)(TimeProvider.System.TimestampFrequency * 10);
        while (TimeProvider.System.GetTimestamp() < deadline)
        {
            screens.Update();
            if (condition())
            {
                return;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"{detail} (status: '{screens.Get<MenusWindow>().Status}', screen: '{screens.Get<MenusWindow>().Screen}').");
    }

    private static AuthResult NoCharacters() => new(
        Guid.Parse("33333333-3333-3333-3333-333333333333"),
        [.. Enumerable.Repeat(new CryBits.Networking.Messages.CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0), 8)],
        0);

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
