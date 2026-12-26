using CryBits.Client.Connection;
using CryBits.Client.Login;
using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Core.Hashing;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;

namespace CryBits.Client.Session;

/// <summary>Signing in, and creating, recovering, changing and deleting accounts.</summary>
public sealed class ClientAccounts
{
    private readonly ClientLink _link;
    private readonly ClientSession _session;
    private readonly ClientCompositionOptions _options;
    private readonly IClientLogin? _login;
    private readonly IClientConnectionFactory _connections;
    private readonly ContentHash _contractHash;
    private readonly ClientModuleHost _modules;
    private readonly ClientCharacters _characters;
    private readonly Func<CancellationToken, Task<ClientCommandResult>> _disconnect;
    private string? _rememberedUsername;
    private string? _rememberedPassword;

    internal ClientAccounts(
        ClientLink link,
        ClientSession session,
        ClientCompositionOptions options,
        IClientLogin? login,
        IClientConnectionFactory connections,
        ContentHash contractHash,
        ClientModuleHost modules,
        ClientCharacters characters,
        Func<CancellationToken, Task<ClientCommandResult>> disconnect)
    {
        _link = link;
        _session = session;
        _options = options;
        _login = login;
        _connections = connections;
        _contractHash = contractHash;
        _modules = modules;
        _characters = characters;
        _disconnect = disconnect;
    }

    /// <summary>Whether a sign-in goes through the login endpoint, which needs the password again.</summary>
    internal bool UsesLoginEndpoint => _login is not null;

    /// <summary>Connects and authenticates.</summary>
    public async Task<ClientCommandResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return ClientCommandResult.Fail("A username and password are required.");
        }

        if (_login is not null)
        {
            return await SecureLoginAsync(username, password, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await _link.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }

        // ConnectAsync completes the transport handshake and moves the machine to Authenticating; login is
        // the next step, so both the transitional state and a completed handshake are valid here.
        if (_session.State != ClientSessionState.Authenticating || _link.Handshake is null)
        {
            return ClientCommandResult.Fail(
                "The server handshake did not complete: the session is in state " + _session.State + ".");
        }

        try
        {
            using var deadline = _link.CreateDeadline(cancellationToken);
            var authenticate = new Authenticate(username, password, ClientLink.NewNonce());

            HandshakeStep submitted = _link.Handshake.SubmitAuthenticate(
                authenticate,
                _link.Now,
                _link.HandshakeDeadline);
            ClientLink.EnsureAccepted(submitted, "the credentials were refused locally");

            await _link.SendAsync(MessageIds.Authenticate, authenticate, deadline.Token).ConfigureAwait(false);

            AuthResult result = await _link.ReadAsync<AuthResult>(MessageIds.AuthResult, deadline.Token)
                .ConfigureAwait(false);

            // The player takes as long as they like to choose; the server owns that timeout.
            HandshakeStep accepted = _link.Handshake.AcceptAuthResult(result, _link.Now, long.MaxValue);
            ClientLink.EnsureAccepted(accepted, "the credentials were refused");

            if (_session.Fire(ClientSessionEvent.Authenticated, _link.Now).Terminated)
            {
                return ClientCommandResult.Fail("The server rejected the session.");
            }

            _characters.Read(result.Characters);

            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            await _disconnect(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>
    /// Creates an account. The session is disconnected afterwards, so the next login starts clean.
    /// </summary>
    /// <param name="username">The account name: letters, digits and underscores.</param>
    /// <param name="password">The password, at least eight characters.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the server refused.</returns>
    public Task<ClientCommandResult> RegisterAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default) =>
        RegisterAsync(username, password, string.Empty, cancellationToken);

    /// <summary>
    /// Creates an account with an optional recovery email address. The session is disconnected
    /// afterwards, so the next login starts clean.
    /// </summary>
    /// <param name="username">The account name: letters, digits and underscores.</param>
    /// <param name="password">The password, at least eight characters.</param>
    /// <param name="email">An optional recovery email address, or blank for none.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the server refused.</returns>
    public async Task<ClientCommandResult> RegisterAsync(
        string username,
        string password,
        string email,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return ClientCommandResult.Fail("A username and password are required.");
        }

        if (_session.State >= ClientSessionState.CharacterSelect)
        {
            return ClientCommandResult.Fail("Log out before creating another account.");
        }

        if (_login is not null)
        {
            try
            {
                RegisterResult registered = await _login
                    .RegisterAsync(username, password, email ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
                return registered.ErrorCode == 0
                    ? ClientCommandResult.Ok(
                        string.IsNullOrEmpty(registered.RecoveryCode) ? null : registered.RecoveryCode)
                    : ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)registered.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientCommandResult.Fail(exception.Message);
            }
        }

        try
        {
            await _link.ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(
                    MessageIds.Register,
                    new Register(username, password, email ?? string.Empty),
                    deadline.Token)
                .ConfigureAwait(false);
            RegisterResult result = await _link.ReadAsync<RegisterResult>(MessageIds.RegisterResult, deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientCommandResult.Ok(
                    string.IsNullOrEmpty(result.RecoveryCode) ? null : result.RecoveryCode)
                : ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
        finally
        {
            await _disconnect(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Requests a password reset token with a recovery code, or by email when the code is blank.
    /// </summary>
    /// <param name="username">The account name.</param>
    /// <param name="recoveryCode">The typed recovery code, or <see langword="null"/> for email recovery.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The reset token and rotated recovery code, or why the request was refused.</returns>
    public async Task<ClientPasswordResetRequest> RequestPasswordResetAsync(
        string username,
        string? recoveryCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return ClientPasswordResetRequest.Fail("A username is required.");
        }

        if (_session.State >= ClientSessionState.CharacterSelect)
        {
            return ClientPasswordResetRequest.Fail("Log out before recovering an account.");
        }

        if (_login is not null)
        {
            try
            {
                PasswordResetRequested requested = await _login
                    .RequestPasswordResetAsync(username, recoveryCode ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
                return requested.ErrorCode == 0
                    ? ClientPasswordResetRequest.Ok(
                        string.IsNullOrEmpty(requested.ResetToken) ? null : requested.ResetToken,
                        string.IsNullOrEmpty(requested.NewRecoveryCode) ? null : requested.NewRecoveryCode)
                    : ClientPasswordResetRequest.Fail(AccountErrorText.Describe((AccountError)requested.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientPasswordResetRequest.Fail(exception.Message);
            }
        }

        try
        {
            await _link.ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(
                    MessageIds.RequestPasswordReset,
                    new RequestPasswordReset(username, recoveryCode ?? string.Empty),
                    deadline.Token)
                .ConfigureAwait(false);
            PasswordResetRequested result = await _link.ReadAsync<PasswordResetRequested>(
                    MessageIds.PasswordResetRequested,
                    deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientPasswordResetRequest.Ok(
                    string.IsNullOrEmpty(result.ResetToken) ? null : result.ResetToken,
                    string.IsNullOrEmpty(result.NewRecoveryCode) ? null : result.NewRecoveryCode)
                : ClientPasswordResetRequest.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientPasswordResetRequest.Fail(exception.Message);
        }
        finally
        {
            await _disconnect(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Sets a new password using a single-use reset token.</summary>
    /// <param name="username">The account name.</param>
    /// <param name="resetToken">The reset token from a recovery, email or admin request.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the reset was refused.</returns>
    public async Task<ClientCommandResult> ResetPasswordAsync(
        string username,
        string resetToken,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(resetToken))
        {
            return ClientCommandResult.Fail("A username and reset token are required.");
        }

        if (_session.State >= ClientSessionState.CharacterSelect)
        {
            return ClientCommandResult.Fail("Log out before resetting a password.");
        }

        if (_login is not null)
        {
            try
            {
                AccountActionResult reset = await _login
                    .ResetPasswordAsync(username, resetToken, newPassword, cancellationToken)
                    .ConfigureAwait(false);
                return reset.ErrorCode == 0
                    ? ClientCommandResult.Ok()
                    : ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)reset.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientCommandResult.Fail(exception.Message);
            }
        }

        try
        {
            await _link.ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(
                    MessageIds.ResetPassword,
                    new ResetPassword(username, resetToken, newPassword),
                    deadline.Token)
                .ConfigureAwait(false);
            AccountActionResult result = await _link.ReadAsync<AccountActionResult>(
                    MessageIds.AccountActionResult,
                    deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientCommandResult.Ok()
                : ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
        finally
        {
            await _disconnect(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Changes the password of the signed-in account and signs out.</summary>
    /// <param name="currentPassword">The current password.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the change was refused.</returns>
    public async Task<ClientCommandResult> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (_login is not null)
        {
            return await SecureAccountActionAsync(
                currentPassword,
                (login, username, nonce, token) => login.ChangePasswordAsync(
                    username, currentPassword, newPassword, nonce, token),
                cancellationToken).ConfigureAwait(false);
        }

        return await SendAccountActionAsync(
            MessageIds.ChangePassword,
            new ChangePassword(currentPassword, newPassword),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the signed-in account and its data and signs out.</summary>
    /// <param name="password">The current password.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the deletion was refused.</returns>
    public async Task<ClientCommandResult> DeleteAccountAsync(
        string password,
        CancellationToken cancellationToken = default)
    {
        if (_login is not null)
        {
            return await SecureAccountActionAsync(
                password,
                (login, username, nonce, token) => login.DeleteAccountAsync(username, password, nonce, token),
                cancellationToken).ConfigureAwait(false);
        }

        return await SendAccountActionAsync(
            MessageIds.DeleteAccount,
            new DeleteAccount(password),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes an account and its data using a single-use reset token.</summary>
    /// <param name="username">The account name.</param>
    /// <param name="resetToken">The reset token from a recovery, email or admin request.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the deletion was refused.</returns>
    public async Task<ClientCommandResult> DeleteAccountWithTokenAsync(
        string username,
        string resetToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(resetToken))
        {
            return ClientCommandResult.Fail("A username and reset token are required.");
        }

        if (_session.State >= ClientSessionState.CharacterSelect)
        {
            return ClientCommandResult.Fail("Log out before deleting the account this way.");
        }

        if (_login is not null)
        {
            try
            {
                AccountActionResult deletion = await _login
                    .DeleteAccountWithTokenAsync(username, resetToken, cancellationToken)
                    .ConfigureAwait(false);
                return deletion.ErrorCode == 0
                    ? ClientCommandResult.Ok()
                    : ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)deletion.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientCommandResult.Fail(exception.Message);
            }
        }

        try
        {
            await _link.ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(
                    MessageIds.DeleteAccountWithToken,
                    new DeleteAccountWithToken(username, resetToken),
                    deadline.Token)
                .ConfigureAwait(false);
            AccountActionResult result = await _link.ReadAsync<AccountActionResult>(
                    MessageIds.AccountActionResult,
                    deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientCommandResult.Ok()
                : ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
        finally
        {
            await _disconnect(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ClientCommandResult> SendAccountActionAsync<T>(
        ushort messageId,
        T request,
        CancellationToken cancellationToken)
        where T : struct
    {
        if (_link.Handshake is null || _session.State < ClientSessionState.CharacterSelect)
        {
            return ClientCommandResult.Fail("Log in before changing account settings.");
        }

        try
        {
            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(messageId, request, deadline.Token).ConfigureAwait(false);
            AccountActionResult result = await _link.ReadAsync<AccountActionResult>(
                    MessageIds.AccountActionResult,
                    deadline.Token)
                .ConfigureAwait(false);
            if (result.ErrorCode != 0)
            {
                return ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
            }

            // The server ends every session of the account after a credential change or deletion.
            await _disconnect(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    private async Task<ClientCommandResult> SecureLoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        if (_session.State != ClientSessionState.Disconnected)
        {
            return ClientCommandResult.Fail(
                "The session is already open; log out before signing in again.");
        }

        try
        {
            var nonce = ClientLink.NewNonce();
            LoginResult result = await _login!
                .SignInAsync(username, password, nonce, cancellationToken)
                .ConfigureAwait(false);
            if (result.ErrorCode != 0)
            {
                return ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
            }

            var credential = new ConnectTokenCredential(
                result.ConnectToken,
                result.ClientToServerRootKey,
                result.ServerToClientRootKey);

            CancellationToken lifetime = _link.EnsureLifetime().Token;
            _session.Fire(ClientSessionEvent.Connect, _link.Now);
            try
            {
                _link.Connection = await _connections.ConnectAsync(credential, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _session.Fire(ClientSessionEvent.ConnectionLost, _link.Now);
                return ClientCommandResult.Fail("The server is unreachable: " + exception.Message);
            }

            _session.Fire(ClientSessionEvent.Connected, _link.Now);
            _link.Handshake = new ClientHandshake(
                new ClientHandshakeOptions(
                    new ProtocolVersion(1, 0),
                    _contractHash,
                    _options.Connection.ClientVersion,
                    Guid.Empty,
                    Capabilities: (ulong)ProtocolCapabilities.Snapshots,
                    RequiredCapabilities: (ulong)ProtocolCapabilities.Snapshots,
                    Contract: _modules is { } summary
                        ? NetworkContract.SummaryFor(summary.Model)
                        : NetworkContract.DevelopmentSummary,
                    AuthenticatedByToken: true));

            HandshakeStep begin = _link.Handshake.Begin();
            ClientLink.EnsureAccepted(begin, "the handshake could not start");

            using var deadline = _link.CreateDeadline(cancellationToken);
            await _link.SendAsync(MessageIds.ClientHello, _link.Handshake.CreateHello(), deadline.Token).ConfigureAwait(false);
            ServerHello hello = await _link.ReadAsync<ServerHello>(MessageIds.ServerHello, deadline.Token)
                .ConfigureAwait(false);
            HandshakeStep accepted = _link.Handshake.AcceptServerHello(
                hello,
                _link.Now,
                _link.HandshakeDeadline);
            ClientLink.EnsureAccepted(accepted, "the server hello was refused");
            _link.KeepClock(hello);

            AuthResult auth = await _link.ReadAsync<AuthResult>(MessageIds.AuthResult, deadline.Token).ConfigureAwait(false);
            HandshakeStep credentials = _link.Handshake.AcceptAuthResult(auth, _link.Now, long.MaxValue);
            ClientLink.EnsureAccepted(credentials, "the credentials were refused");

            _session.Fire(ClientSessionEvent.HandshakeSucceeded, _link.Now);
            if (_session.Fire(ClientSessionEvent.Authenticated, _link.Now).Terminated)
            {
                return ClientCommandResult.Fail("The server rejected the session.");
            }

            _characters.Read(auth.Characters);
            _rememberedUsername = username;
            _rememberedPassword = password;
            return ClientCommandResult.Ok();
        }
        catch (LoginEndpointException exception)
        {
            await _disconnect(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Fail(exception.Message);
        }
        catch (ClientProtocolException exception)
        {
            await _disconnect(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    private async Task<ClientCommandResult> SecureAccountActionAsync(
        string currentPassword,
        Func<IClientLogin, string, Guid, CancellationToken, Task<AccountActionResult>> action,
        CancellationToken cancellationToken)
    {
        if (_rememberedUsername is null)
        {
            return ClientCommandResult.Fail("Log in before changing account settings.");
        }

        try
        {
            AccountActionResult result = await action(
                    _login!,
                    _rememberedUsername,
                    ClientLink.NewNonce(),
                    cancellationToken)
                .ConfigureAwait(false);
            if (result.ErrorCode != 0)
            {
                return ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
            }

            await _disconnect(cancellationToken).ConfigureAwait(false);
            _rememberedPassword = null;
            return ClientCommandResult.Ok();
        }
        catch (LoginEndpointException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>Signs in again with the remembered account, after the connection was dropped.</summary>
    internal async Task<ClientCommandResult> SignInAgainAsync(CancellationToken cancellationToken)
    {
        if (_rememberedUsername is null || _rememberedPassword is null)
        {
            return ClientCommandResult.Fail("Enter the account and password to sign in again.");
        }

        return await SecureLoginAsync(_rememberedUsername, _rememberedPassword, cancellationToken)
            .ConfigureAwait(false);
    }

    internal void Forget()
    {
        _rememberedPassword = null;
        _rememberedUsername = null;
    }
}
