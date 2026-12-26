using CryBits.Client.Connection;
using CryBits.Client.Login;
using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Core.Hashing;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;

namespace CryBits.Client.Session;

/// <summary>
/// Signing in, and creating, recovering, changing and deleting accounts. All of it goes to the server's TLS
/// login endpoint; the game connection only takes the single-use token that signing in returns.
/// </summary>
public sealed class ClientAccounts
{
    private readonly ClientLink _link;
    private readonly ClientSession _session;
    private readonly ClientCompositionOptions _options;
    private readonly IClientLogin _login;
    private readonly IClientConnectionFactory _connections;
    private readonly ContentHash _contractHash;
    private readonly ClientModuleHost _modules;
    private readonly ClientCharacters _characters;
    private readonly Func<CancellationToken, Task<ClientCommandResult>> _disconnect;
    private string? _rememberedUsername;

    internal ClientAccounts(
        ClientLink link,
        ClientSession session,
        ClientCompositionOptions options,
        IClientLogin login,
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

        if (_session.State != ClientSessionState.Disconnected)
        {
            return ClientCommandResult.Fail(
                "The session is already open; log out before signing in again.");
        }

        try
        {
            var nonce = ClientLink.NewNonce();
            LoginResult result = await _login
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
                    ProtocolVersion.Current,
                    _contractHash,
                    _options.Connection.ClientVersion,
                    Guid.Empty,
                    Capabilities: (ulong)ProtocolCapabilities.Snapshots,
                    RequiredCapabilities: (ulong)ProtocolCapabilities.Snapshots,
                    Contract: NetworkContract.DevelopmentSummaryFor(_modules?.Model ?? RpgShared.Model),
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

    /// <summary>
    /// Creates an account. It does not sign in.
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
    /// Creates an account with an optional recovery email address. It does not sign in.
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

    /// <summary>Changes the password of the signed-in account and signs out.</summary>
    /// <param name="currentPassword">The current password.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the change was refused.</returns>
    public Task<ClientCommandResult> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        AccountActionAsync(
            (username, nonce, token) => _login.ChangePasswordAsync(
                username, currentPassword, newPassword, nonce, token),
            cancellationToken);

    /// <summary>Deletes the signed-in account and its data and signs out.</summary>
    /// <param name="password">The current password.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the deletion was refused.</returns>
    public Task<ClientCommandResult> DeleteAccountAsync(
        string password,
        CancellationToken cancellationToken = default) =>
        AccountActionAsync(
            (username, nonce, token) => _login.DeleteAccountAsync(username, password, nonce, token),
            cancellationToken);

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

    private async Task<ClientCommandResult> AccountActionAsync(
        Func<string, Guid, CancellationToken, Task<AccountActionResult>> action,
        CancellationToken cancellationToken)
    {
        if (_rememberedUsername is null)
        {
            return ClientCommandResult.Fail("Log in before changing account settings.");
        }

        try
        {
            AccountActionResult result = await action(_rememberedUsername, ClientLink.NewNonce(), cancellationToken)
                .ConfigureAwait(false);
            if (result.ErrorCode != 0)
            {
                return ClientCommandResult.Fail(AccountErrorText.Describe((AccountError)result.ErrorCode));
            }

            // The server ends every session of the account after a credential change or deletion.
            await _disconnect(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (LoginEndpointException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    internal void Forget()
    {
        _rememberedUsername = null;
    }
}
