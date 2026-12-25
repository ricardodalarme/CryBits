using CryBits.Client;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Login;
using CryBits.Client.Modules;
using CryBits.Client.Replication;
using CryBits.Client.Startup;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Errors;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Networking.Versioning;
using CryBits.Rendering.Views;
using System.Buffers;
using System.Text;
using WireCharacterSummary = CryBits.Networking.Messages.CharacterSummary;

namespace CryBits.Client.Session;

/// <summary>
/// A client protocol failure the host reports at startup instead of retrying forever.
/// </summary>
/// <remarks>The message is player-safe and never contains a credential, a token, or a password.</remarks>
public sealed class ClientProtocolException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="detail">The player-safe detail.</param>
    /// <param name="inner">The underlying failure, when any.</param>
    public ClientProtocolException(string detail, Exception? inner = null)
        : base(detail, inner)
    {
    }
}

/// <summary>
/// The startup and steady-state client protocol flow.
/// </summary>
/// <remarks>
/// <para>
/// This is the one object the host drives. It owns the <see cref="ClientSession"/> state machine, the
/// handshake, the content load, and the receive loop; it exposes the runtime the screen binds to. The
/// <see cref="IClientSessionCommands"/> implementation keeps the screens free of protocol types.
/// </para>
/// <para>
/// The handshake is request/response and runs on the caller's thread before the shell shows the game. After
/// <c>ZoneReady</c> the receive loop only enqueues immutable frames; <see cref="Pump"/> drains them on the
/// client loop thread and applies snapshots to the replica. No network callback mutates the replica, so the
/// event stream stays single-threaded (ADR-044).
/// </para>
/// </remarks>
public sealed partial class LiveClientSession : IClientSessionCommands, ICommandSink, IAsyncDisposable
{
    private readonly IClientConnectionFactory _connections;
    private readonly IContentSnapshotLoader _content;
    private readonly ContentCache _cache;
    private readonly ActiveContent _activeContent;
    private readonly ClientRuntime _runtime;
    private readonly ClientSession _session;
    private readonly ClientUiLocalPlayer _localPlayer;
    private readonly ClientCompositionOptions _options;
    private readonly ClientModuleHost? _modules;
    private readonly Func<long> _clock;
    private readonly Queue<ClientInboundFrame> _inbound = new();
    private readonly List<CharacterSummary> _characters = [];
    private readonly SemaphoreSlim _receiveGate = new(1, 1);
    private readonly FrameSequence _commandSequences = new(initialSequence: 1);
    private const int MaxRedundantMoveInputs = 4;
    private readonly IClientLogin? _login;
    private readonly ContentHash _contractHash;
    private readonly List<(uint Sequence, byte[] Frame)> _recentMoveFrames = [];
    private uint _lastMoveAckSequence;
    private string? _rememberedUsername;
    private string? _rememberedPassword;

    private CancellationTokenSource? _lifetime;
    private IClientConnection? _connection;
    private ClientHandshake? _handshake;
    private Task? _receiveLoop;
    private Guid _zone;
    private ClientInboundFrame? _pendingSnapshot;
    private long _snapshotCount;
    private long _decodeFailures;
    private long _eventCount;
    private long _coalescedSnapshots;

    /// <summary>Creates the session.</summary>
    /// <param name="connections">The connection factory.</param>
    /// <param name="content">The content snapshot loader.</param>
    /// <param name="runtime">The client runtime façade.</param>
    /// <param name="localPlayer">The local player hand-off object.</param>
    /// <param name="options">The composition options.</param>
    /// <param name="clock">A monotonic millisecond clock, or <see langword="null"/> for the default.</param>
    /// <param name="cache">The in-memory content cache to stage and activate, or <see langword="null"/> for one.</param>
    /// <param name="activeContent">The active content catalog the UI reads, or <see langword="null"/> for one.</param>
    /// <param name="modules">The game's loaded modules, or <see langword="null"/> when none were loaded.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public LiveClientSession(
        IClientConnectionFactory connections,
        IContentSnapshotLoader content,
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ClientCompositionOptions options,
        Func<long>? clock = null,
        ContentCache? cache = null,
        ActiveContent? activeContent = null,
        ClientModuleHost? modules = null)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _localPlayer = localPlayer ?? throw new ArgumentNullException(nameof(localPlayer));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _cache = cache ?? new ContentCache();
        _activeContent = activeContent ?? new ActiveContent();
        // Without a game's modules the engine's own commands, such as map notes, still have to be sent.
        _modules = modules ?? new ClientModuleHost(
            new GameBuilder().Add<RpgShared>().AddClient(new Screens.BuiltInWindows()).Build());

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        _clock = clock ?? (() => stopwatch.ElapsedMilliseconds);
        _session = new ClientSession();
        _contractHash = _modules is { } moduleHost ? NetworkContract.HashFor(moduleHost.Model) : NetworkContract.Hash;
        if (_connections is IClientLoginFactory loginFactory && !_options.Connection.TrustedLoopback)
        {
            _login = loginFactory.CreateLogin(_contractHash, _options.Connection.ClientVersion);
        }
    }

    /// <summary>The session state machine.</summary>
    public ClientSession Session => _session;

    /// <summary>World ticks that had passed when the server's ticks started.</summary>
    public ulong ClockOffset { get; private set; }

    /// <summary>The server's ticks per second.</summary>
    public int TickRate { get; private set; } = 30;

    /// <summary>The client runtime the screen binds to.</summary>
    public ClientRuntime Runtime => _runtime;

    /// <summary>The local player identity the UI reads.</summary>
    public ClientUiLocalPlayer LocalPlayer => _localPlayer;

    /// <summary>The active content revision, or empty before the first load.</summary>
    public ContentRevision ContentRevision { get; private set; } = ContentRevision.Empty;

    /// <summary>The zone the server placed the player in, or empty.</summary>
    public Guid Zone => _zone;

    /// <summary>The number of snapshots applied.</summary>
    public long SnapshotCount => _snapshotCount;

    /// <summary>The number of frames that failed to decode.</summary>
    public long DecodeFailures => _decodeFailures;

    /// <summary>The number of control events published.</summary>
    public long EventCount => _eventCount;

    /// <summary>The number of module commands that could not be encoded or sent.</summary>
    public long ModuleCommandFailures { get; private set; }

    /// <summary>The number of older snapshots replaced by a newer one before a pump.</summary>
    public long CoalescedSnapshots => _coalescedSnapshots;

    /// <summary>Returns whether a newer snapshot is waiting for the next pump.</summary>
    public bool HasPendingSnapshot => _pendingSnapshot is not null;

    /// <summary>Returns whether the session is live.</summary>
    public bool IsActive => _session.IsActive;

    /// <summary>
    /// The last error the server reported in the live session, such as why it is about to close it. It is
    /// read before <see cref="DisconnectAsync"/>, which clears it.
    /// </summary>
    public ProtocolErrorCode? ServerError { get; private set; }

    /// <summary>Connects the transport and completes the opening handshake.</summary>
    /// <param name="ct">Cancels the connect.</param>
    /// <returns>A task that completes when the server hello was accepted.</returns>
    /// <exception cref="ClientProtocolException">The transport or handshake failed.</exception>
    public async Task ConnectAsync(CancellationToken ct)
    {
        if (_session.State != ClientSessionState.Disconnected)
        {
            return;
        }

        CancellationToken lifetime = EnsureLifetime().Token;
        _session.Fire(ClientSessionEvent.Connect, _clock());

        try
        {
            _connection = await _connections.ConnectAsync(ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
            throw new ClientProtocolException("The server is unreachable: " + exception.Message, exception);
        }

        _session.Fire(ClientSessionEvent.Connected, _clock());

        _handshake = new ClientHandshake(
            new ClientHandshakeOptions(
                new ProtocolVersion(1, 0),
                _modules is { } modules ? NetworkContract.HashFor(modules.Model) : NetworkContract.Hash,
                _options.Connection.ClientVersion,
                Guid.Empty,
                Capabilities: (ulong)ProtocolCapabilities.Snapshots,
                RequiredCapabilities: (ulong)ProtocolCapabilities.Snapshots,
                Contract: _modules is { } summary
                    ? NetworkContract.SummaryFor(summary.Model)
                    : NetworkContract.DevelopmentSummary));

        HandshakeStep begin = _handshake.Begin();
        EnsureAccepted(begin, "the handshake could not start");

        using var deadline = CreateDeadline(ct);
        await SendAsync(MessageIds.ClientHello, _handshake.CreateHello(), deadline.Token).ConfigureAwait(false);

        ServerHello hello = await ReadAsync<ServerHello>(MessageIds.ServerHello, deadline.Token)
            .ConfigureAwait(false);
        HandshakeStep accepted = _handshake.AcceptServerHello(
            hello,
            _clock(),
            _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
        EnsureAccepted(accepted, "the server hello was refused");
        KeepClock(hello);

        _session.Fire(ClientSessionEvent.HandshakeSucceeded, _clock());
    }

    private void KeepClock(in ServerHello hello)
    {
        ClockOffset = hello.ClockOffset;
        TickRate = Math.Max(1, (int)hello.TickRate);
    }

    /// <inheritdoc />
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
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }

        // ConnectAsync completes the transport handshake and moves the machine to Authenticating; login is
        // the next step, so both the transitional state and a completed handshake are valid here.
        if (_session.State != ClientSessionState.Authenticating || _handshake is null)
        {
            return ClientCommandResult.Fail(
                "The server handshake did not complete: the session is in state " + _session.State + ".");
        }

        try
        {
            using var deadline = CreateDeadline(cancellationToken);
            var authenticate = new Authenticate(username, password, NewNonce());

            HandshakeStep submitted = _handshake.SubmitAuthenticate(
                authenticate,
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(submitted, "the credentials were refused locally");

            await SendAsync(MessageIds.Authenticate, authenticate, deadline.Token).ConfigureAwait(false);

            AuthResult result = await ReadAsync<AuthResult>(MessageIds.AuthResult, deadline.Token)
                .ConfigureAwait(false);

            // The player takes as long as they like to choose; the server owns that timeout.
            HandshakeStep accepted = _handshake.AcceptAuthResult(result, _clock(), long.MaxValue);
            EnsureAccepted(accepted, "the credentials were refused");

            if (_session.Fire(ClientSessionEvent.Authenticated, _clock()).Terminated)
            {
                return ClientCommandResult.Fail("The server rejected the session.");
            }

            ReadCharacters(result.Characters);


            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default)
    {
        if (_session.State < ClientSessionState.CharacterSelect)
        {
            return Task.FromResult(CharacterListResult.Fail("Authenticate before requesting characters."));
        }

        return Task.FromResult(CharacterListResult.Ok([.. _characters]));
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
                    : ClientCommandResult.Fail(Describe((AccountError)registered.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientCommandResult.Fail(exception.Message);
            }
        }

        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(
                    MessageIds.Register,
                    new Register(username, password, email ?? string.Empty),
                    deadline.Token)
                .ConfigureAwait(false);
            RegisterResult result = await ReadAsync<RegisterResult>(MessageIds.RegisterResult, deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientCommandResult.Ok(
                    string.IsNullOrEmpty(result.RecoveryCode) ? null : result.RecoveryCode)
                : ClientCommandResult.Fail(Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
        finally
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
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
                    : ClientPasswordResetRequest.Fail(Describe((AccountError)requested.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientPasswordResetRequest.Fail(exception.Message);
            }
        }

        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(
                    MessageIds.RequestPasswordReset,
                    new RequestPasswordReset(username, recoveryCode ?? string.Empty),
                    deadline.Token)
                .ConfigureAwait(false);
            PasswordResetRequested result = await ReadAsync<PasswordResetRequested>(
                    MessageIds.PasswordResetRequested,
                    deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientPasswordResetRequest.Ok(
                    string.IsNullOrEmpty(result.ResetToken) ? null : result.ResetToken,
                    string.IsNullOrEmpty(result.NewRecoveryCode) ? null : result.NewRecoveryCode)
                : ClientPasswordResetRequest.Fail(Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientPasswordResetRequest.Fail(exception.Message);
        }
        finally
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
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
                    : ClientCommandResult.Fail(Describe((AccountError)reset.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientCommandResult.Fail(exception.Message);
            }
        }

        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(
                    MessageIds.ResetPassword,
                    new ResetPassword(username, resetToken, newPassword),
                    deadline.Token)
                .ConfigureAwait(false);
            AccountActionResult result = await ReadAsync<AccountActionResult>(
                    MessageIds.AccountActionResult,
                    deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientCommandResult.Ok()
                : ClientCommandResult.Fail(Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
        finally
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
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
                    : ClientCommandResult.Fail(Describe((AccountError)deletion.ErrorCode));
            }
            catch (LoginEndpointException exception)
            {
                return ClientCommandResult.Fail(exception.Message);
            }
        }

        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(
                    MessageIds.DeleteAccountWithToken,
                    new DeleteAccountWithToken(username, resetToken),
                    deadline.Token)
                .ConfigureAwait(false);
            AccountActionResult result = await ReadAsync<AccountActionResult>(
                    MessageIds.AccountActionResult,
                    deadline.Token)
                .ConfigureAwait(false);
            return result.ErrorCode == 0
                ? ClientCommandResult.Ok()
                : ClientCommandResult.Fail(Describe((AccountError)result.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
        finally
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<ClientCommandResult> SendAccountActionAsync<T>(
        ushort messageId,
        T request,
        CancellationToken cancellationToken)
        where T : struct
    {
        if (_handshake is null || _session.State < ClientSessionState.CharacterSelect)
        {
            return ClientCommandResult.Fail("Log in before changing account settings.");
        }

        try
        {
            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(messageId, request, deadline.Token).ConfigureAwait(false);
            AccountActionResult result = await ReadAsync<AccountActionResult>(
                    MessageIds.AccountActionResult,
                    deadline.Token)
                .ConfigureAwait(false);
            if (result.ErrorCode != 0)
            {
                return ClientCommandResult.Fail(Describe((AccountError)result.ErrorCode));
            }

            // The server ends every session of the account after a credential change or deletion.
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        CancellationToken cancellationToken = default) =>
        CreateCharacterAsync(name, Guid.Empty, cancellationToken);

    /// <summary>Creates a character of one class.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="classId">The class definition, or <see cref="Guid.Empty"/> for the game's default.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the server refused.</returns>
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        Guid classId,
        CancellationToken cancellationToken = default) =>
        CreateCharacterAsync(name, classId, Guid.Empty, cancellationToken);

    /// <summary>Creates a character of one class with a look the class offers.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="classId">The class definition, or <see cref="Guid.Empty"/> for the game's default.</param>
    /// <param name="lookId">The look definition, or <see cref="Guid.Empty"/> for the class's first offered look.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Success, or why the server refused.</returns>
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        Guid classId,
        Guid lookId,
        CancellationToken cancellationToken = default) =>
        ChangeCharactersAsync(
            MessageIds.CreateCharacter,
            new CreateCharacter(name, classId, lookId),
            cancellationToken);

    /// <inheritdoc />
    public Task<ClientCommandResult> DeleteCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default) =>
        Guid.TryParse(characterId, out Guid id)
            ? ChangeCharactersAsync(MessageIds.DeleteCharacter, new DeleteCharacter(id), cancellationToken)
            : Task.FromResult(ClientCommandResult.Fail("Select a character to delete."));

    private async Task<ClientCommandResult> ChangeCharactersAsync<T>(
        ushort messageId,
        T request,
        CancellationToken cancellationToken)
        where T : struct
    {
        if (_handshake is null || _session.State != ClientSessionState.CharacterSelect)
        {
            return ClientCommandResult.Fail("Authenticate before changing characters.");
        }

        try
        {
            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(messageId, request, deadline.Token).ConfigureAwait(false);
            CharacterList list = await ReadAsync<CharacterList>(MessageIds.CharacterList, deadline.Token)
                .ConfigureAwait(false);
            _handshake.ReplaceCharacters([.. list.Characters.Select(static character => character.CharacterId)]);
            ReadCharacters(list.Characters);
            return list.ErrorCode == 0
                ? ClientCommandResult.Ok()
                : ClientCommandResult.Fail(Describe((AccountError)list.ErrorCode));
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    private void ReadCharacters(IEnumerable<WireCharacterSummary> characters)
    {
        _characters.Clear();
        foreach (WireCharacterSummary character in characters)
        {
            if (character.CharacterId != Guid.Empty)
            {
                _characters.Add(
                    new CharacterSummary(
                        character.CharacterId.ToString("D"),
                        character.Name,
                        character.Level,
                        character.ClassId.ToString("D")));
            }
        }
    }

    private static string Describe(AccountError error) => error switch
    {
        AccountError.InvalidName => "That name is not allowed. Use 3 or more letters and digits.",
        AccountError.NameTooShort => "That name is too short. Use 3 or more characters.",
        AccountError.NameTooLong => "That name is too long. Use at most 20 characters.",
        AccountError.NameHasInvalidCharacters => "That name can use only letters, digits and underscores.",
        AccountError.NameReserved => "That name is reserved.",
        AccountError.NameLooksLikeAnother => "That name uses characters that look like another name or a reserved word.",
        AccountError.NameTaken => "That name is already taken.",
        AccountError.InvalidPassword => "The password must have 8 to 128 characters.",
        AccountError.RegistrationClosed => "This server does not accept new accounts.",
        AccountError.TooManyAttempts => "Too many attempts. Wait a minute and try again.",
        AccountError.TooManyCharacters => "This account has no free character slot.",
        AccountError.UnknownClass => "The game has no such class.",
        AccountError.UnknownLook => "The game does not offer that look for this class.",
        AccountError.CharacterNotFound => "That character no longer exists.",
        AccountError.CharacterInUse => "That character is playing right now.",
        AccountError.InvalidRecoveryCode => "That recovery code is not valid.",
        AccountError.InvalidResetToken => "That reset code is not valid or was already used.",
        AccountError.ResetTokenExpired => "That reset code has expired. Request a new one.",
        AccountError.InvalidCurrentPassword => "That password is not correct.",
        AccountError.EmailRecoveryUnavailable => "Email recovery is not available on this server.",
        AccountError.AccountNotFound => "That account does not exist.",
        AccountError.InvalidEmail => "That email address is not valid.",
        AccountError.InvalidCredentials => "The username or password is incorrect.",
        _ => "The server could not complete the request.",
    };

    /// <inheritdoc />
    public async Task<ClientCommandResult> SelectCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default)
    {
        if (_handshake is null
            || _session.State != ClientSessionState.CharacterSelect
            || !Guid.TryParse(characterId, out Guid id))
        {
            return ClientCommandResult.Fail("Select a character after authenticating.");
        }

        if (_session.Fire(ClientSessionEvent.CharacterChosen, _clock()).Terminated)
        {
            return ClientCommandResult.Fail("The session closed before character selection.");
        }

        try
        {
            using var deadline = CreateDeadline(cancellationToken);

            HandshakeStep select = _handshake.SubmitSelectCharacter(
                new SelectCharacter(id),
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(select, "the character selection was refused");

            await SendAsync(MessageIds.SelectCharacter, new SelectCharacter(id), deadline.Token)
                .ConfigureAwait(false);

            ContentManifest manifest = await ReadAsync<ContentManifest>(MessageIds.ContentManifest, deadline.Token)
                .ConfigureAwait(false);

            HandshakeStep accepted = _handshake.AcceptContentManifest(
                manifest,
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(accepted, "the content manifest was refused");

            ContentRevision revision = new(manifest.ContentRevision);

            // Stage before the download so the cache pins the revision while its blobs arrive; a
            // budget-pressure store must not evict the set the switch is about to activate (ADR-042).
            _cache.Stage(revision);

            ContentSnapshotLoadResult loaded = await _content.LoadAsync(revision, cancellationToken)
                .ConfigureAwait(false);
            if (!loaded.Success || loaded.Snapshot is null)
            {
                _cache.DiscardStaged();
                return ClientCommandResult.Fail(
                    "The announced content revision could not be loaded: " + loaded.Error);
            }

            if (!_cache.TryRead(revision, loaded.BundleHash, out _))
            {
                _cache.DiscardStaged();
                return ClientCommandResult.Fail(
                    "The content cache does not hold the verified bundle the server announced.");
            }

            ContentCacheResult activation = _cache.ActivateStaged();
            if (!activation.Success)
            {
                return ClientCommandResult.Fail(
                    "The content revision could not be activated: " + activation.Status);
            }

            _activeContent.Activate(loaded.Snapshot);

            Guid zone = manifest.ZoneId != Guid.Empty ? manifest.ZoneId : _options.Connection.ZoneId;

            _zone = zone;
            ContentRevision = revision;
            _runtime.Synchronizer.SetZone(new ZoneId(zone));

            if (_session.Fire(ClientSessionEvent.ContentLoaded, _clock()).Terminated)
            {
                return ClientCommandResult.Fail("The session closed while content was loading.");
            }

            HandshakeStep ready = _handshake.SubmitZoneReady(
                new ZoneReady(zone, revision.Value),
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(ready, "the zone readiness was refused");

            await SendAsync(MessageIds.ZoneReady, new ZoneReady(zone, revision.Value), deadline.Token)
                .ConfigureAwait(false);

            if (_session.Fire(ClientSessionEvent.ZoneEntered, _clock()).Terminated)
            {
                return ClientCommandResult.Fail("The session closed on zone entry.");
            }

            // A character's entity key is its character identity, which is how the replica names the player.
            _localPlayer.Key = new EntityKey(id);
            _runtime.SetLocalPlayer(_localPlayer.Key);
            CharacterSummary? selected = _characters.Find(character =>
                string.Equals(character.Id, id.ToString("D"), StringComparison.OrdinalIgnoreCase));
            if (selected is not null)
            {
                _localPlayer.Name = selected.Name;
                _localPlayer.Level = selected.Level;
                _localPlayer.ClassId = selected.ClassId;
            }

            StartReceiveLoop();
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> SendChatAsync(
        string message,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return ClientCommandResult.Fail("A message is required.");
        }

        // The wire and the simulation hold 256 bytes; sending more would cut the line without a word.
        if (Encoding.UTF8.GetByteCount(message) > FixedString256.Capacity)
        {
            return ClientCommandResult.Fail("That message is too long.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new ChatCommand(
                actor,
                sequence,
                CryBits.Contracts.Commands.ChatChannel.Local,
                FixedString256.From(message),
                default),
            "chat message",
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> SendAdminCommandAsync(
        AdminActionKind action,
        string target = "",
        string text = "",
        Guid map = default,
        int x = 0,
        int y = 0,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (Encoding.UTF8.GetByteCount(target ?? string.Empty) > 128
            || Encoding.UTF8.GetByteCount(text ?? string.Empty) > 256)
        {
            return ClientCommandResult.Fail("The administrative command text is too long.");
        }

        try
        {
            await SendAsync(
                    MessageIds.AdminCommandRequest,
                    new AdminCommandRequest(
                        action,
                        target ?? string.Empty,
                        text ?? string.Empty,
                        map,
                        x,
                        y),
                    cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>Asks the server to spend one unspent stat point on an attribute of the local player.</summary>
    /// <param name="attribute">The attribute that receives the point.</param>
    /// <param name="cancellationToken">A token that cancels the send.</param>
    /// <returns>
    /// Success when the request was sent. The server decides whether a point is spent; the next snapshot
    /// carries the result.
    /// </returns>
    public async Task<ClientCommandResult> AllocateStatAsync(
        AttributeKind attribute,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new AllocateStatCommand(actor, sequence, attribute),
            "stat allocation",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Spends one stat point on a content-defined stat.</summary>
    /// <param name="statKey">The stable key of the stat, such as <c>luck</c>.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> AllocateNamedStatAsync(
        string statKey,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new AllocateStatCommand(actor, sequence, statKey),
            "stat allocation",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Requests cancellation of one of the local player's own positive active statuses.</summary>
    /// <param name="statusId">The status definition identity to cancel.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> CancelStatusAsync(
        ContentId<StatusDefinition> statusId,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new CancelStatusCommand(actor, sequence, statusId),
            "status cancellation",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Requests that a known spell be put on a hotbar position.</summary>
    /// <param name="hotbarSlot">The hotbar position.</param>
    /// <param name="spellId">The spell.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> BindSpellAsync(
        int hotbarSlot,
        ContentId<SpellDefinition> spellId,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new BindSpellCommand(actor, sequence, hotbarSlot, spellId),
            "spell binding",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends one module command of the local player.</summary>
    /// <typeparam name="T">The module command type.</typeparam>
    /// <param name="command">The command value; entity handles name session aliases.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the command was framed and sent.</returns>
    public async Task<ClientCommandResult> SendModuleCommandAsync<T>(
        T command,
        CancellationToken cancellationToken = default)
        where T : struct
    {
        try
        {
            if (!_session.CanSendCommands || _connection is null)
            {
                return ClientCommandResult.Fail("The session is not live.");
            }

            if (_modules is null)
            {
                return ClientCommandResult.Fail("This game has no modules.");
            }

            if (_localPlayer.Key.IsEmpty
                || !_runtime.Synchronizer.World.TryGet(_localPlayer.Key, out ReplicaEntity? local))
            {
                return ClientCommandResult.Fail("The session has no placed local player yet.");
            }

            if (!_modules.Commands.TryEncode(typeof(T), command, out ushort contract, out byte[] payload))
            {
                return ClientCommandResult.Fail("The module command could not be encoded.");
            }

            uint sequence = _commandSequences.Next(MessageChannel.Commands);
            var message = new ModuleCommand(local.WireId.Value, sequence, contract, payload);
            var body = new ArrayBufferWriter<byte>(64);
            if (!MessageRegistry.TryWrite(MessageIds.ModuleCommand, message, body))
            {
                return ClientCommandResult.Fail("The module command could not be written.");
            }

            if (body.WrittenCount > FrameCodec.GetMaxPayloadLength(MessageChannel.Commands))
            {
                return ClientCommandResult.Fail("The module command is too large to send.");
            }

            var framed = new ArrayBufferWriter<byte>(FrameCodec.StreamHeaderLength + body.WrittenCount);
            FrameCodec.Write(
                framed,
                FrameCodec.CreateHeader(
                    MessageIds.ModuleCommand,
                    FrameFlags.None,
                    MessageChannel.Commands,
                    sequence,
                    body.WrittenSpan),
                body.WrittenSpan);

            await _connection.SendFramedAsync(ChannelKind.Commands, framed.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            return ClientCommandResult.Fail("The module command could not be sent: " + exception.Message);
        }
    }

    /// <inheritdoc />
    void ICommandSink.Send<T>(in T command) => _ = SendModuleCommandObservedAsync(command);

    private async Task SendModuleCommandObservedAsync<T>(T command)
        where T : struct
    {
        ClientCommandResult result;
        try
        {
            result = await SendModuleCommandAsync(command).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            ModuleCommandFailures++;
            System.Diagnostics.Debug.WriteLine(
                "A module command failed: " + (result.Error ?? "unknown error"));
        }
    }

    /// <summary>Frames one command of the local player and sends it on the command channel.</summary>
    private async Task<ClientCommandResult> SendCommandAsync(
        Func<EntityHandle, uint, object> create,
        string name,
        CancellationToken cancellationToken,
        WireEntityLookup? targets = null,
        Func<uint, PendingCommand>? predicted = null)
    {
        if (_localPlayer.Key.IsEmpty)
        {
            return ClientCommandResult.Fail("The session has no placed local player yet.");
        }

        if (!_runtime.Synchronizer.World.TryGet(_localPlayer.Key, out ReplicaEntity? local))
        {
            return ClientCommandResult.Fail("The local player is not in the replica yet.");
        }

        // One sequence authority for every command: the payload sequence and the frame sequence come from
        // the same allocator, so the server can never see two different numbers for one request.
        uint sequence = _commandSequences.Next(MessageChannel.Commands);
        var actor = new EntityHandle(0, 0);
        var encoder = new ClientCommandEncoder(actor, local.WireId, targets);

        var payload = new ArrayBufferWriter<byte>(64);
        if (!encoder.TryEncode(create(actor, sequence), payload, out CommandEncodeError error))
        {
            return ClientCommandResult.Fail($"The {name} could not be encoded: " + error.Detail);
        }

        // Apply the predicted effect before awaiting the transport, so the character moves in the frame
        // the key was read. A failed send retires the pending command again.
        PendingCommand? pending = predicted?.Invoke(sequence);
        if (pending is { } pendingCommand)
        {
            _runtime.Prediction?.Predict(pendingCommand);
        }

        try
        {
            await _connection!.SendFramedAsync(ChannelKind.Commands, payload.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (pending is { } failedCommand)
            {
                _runtime.Prediction?.Reject(failedCommand.Sequence);
            }

            return ClientCommandResult.Fail($"The {name} could not be sent: " + exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisconnectAsync(cancellationToken).ConfigureAwait(false);

        _session.Reset();
        _handshake = null;
        _runtime.Reset(new Position(default, default, Direction.Down));
        _runtime.Synchronizer.Reset();
        _characters.Clear();
        ContentRevision = ContentRevision.Empty;
        _zone = Guid.Empty;

        if (_login is not null)
        {
            if (_rememberedUsername is null || _rememberedPassword is null)
            {
                return ClientCommandResult.Fail("Enter the account and password to sign in again.");
            }

            return await SecureLoginAsync(_rememberedUsername, _rememberedPassword, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_session.State == ClientSessionState.Active)
        {
            _session.Fire(ClientSessionEvent.Disconnect, _clock());
        }

        await StopReceiveLoopAsync().ConfigureAwait(false);

        if (_connection is not null)
        {
            IClientConnection connection = _connection;
            _connection = null;
            try
            {
                await connection.CloseAsync(TransportCloseReason.Normal).AsTask().WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // A bounded close is allowed to give up; the transport is already being torn down.
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (_session.State == ClientSessionState.Draining)
        {
            _session.Fire(ClientSessionEvent.Drained, _clock());
        }

        _session.Reset();
        ServerError = null;
        _recentMoveFrames.Clear();
        _lastMoveAckSequence = 0;
        return ClientCommandResult.Ok();
    }

    /// <summary>Sends one already-framed gameplay command.</summary>
    /// <param name="framedPayload">The complete W5-C frame produced by the command encoder.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    /// <exception cref="InvalidOperationException">The session is not live.</exception>
    public ValueTask SendCommandFrameAsync(ReadOnlyMemory<byte> framedPayload, CancellationToken ct)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            throw new InvalidOperationException("The session is not active; commands cannot be sent.");
        }

        return _connection.SendFramedAsync(ChannelKind.Commands, framedPayload, ct);
    }

    /// <summary>Drains the frames received since the last pump and applies them.</summary>
    /// <returns>The number of frames applied.</returns>
    /// <remarks>
    /// Snapshots are applied only while the session may apply them. A control event is decoded through the
    /// generated registry and published to the single event stream; an unknown event is counted as a decode
    /// failure rather than closing the session, so a newer server fact cannot take the client down.
    /// </remarks>
    public int Pump()
    {
        var applied = 0;

        ClientInboundFrame? snapshot;
        lock (_inbound)
        {
            snapshot = _pendingSnapshot;
            _pendingSnapshot = null;
        }

        if (snapshot is { } pending)
        {
            ApplySnapshot(pending.Payload);
            applied++;
        }

        while (true)
        {
            ClientInboundFrame frame;
            lock (_inbound)
            {
                if (_inbound.Count == 0)
                {
                    break;
                }

                frame = _inbound.Dequeue();
            }

            applied++;
            ApplyControl(frame);
        }

        return applied;
    }

    /// <summary>Forgets every derived table and returns to a disconnected state.</summary>
    public void Reset()
    {
        _runtime.Reset(new Position(default, default, Direction.Down));
        _runtime.SetLocalPlayer(EntityKey.Empty);
        _session.Reset();
        _handshake = null;
        _characters.Clear();
        ContentRevision = ContentRevision.Empty;
        _zone = Guid.Empty;
        _localPlayer.Key = default;
        _recentMoveFrames.Clear();
        _lastMoveAckSequence = 0;
        lock (_inbound)
        {
            _inbound.Clear();
            _pendingSnapshot = null;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _rememberedPassword = null;
        _rememberedUsername = null;
        if (_connection is not null)
        {
            await DisconnectAsync().ConfigureAwait(false);
        }

        await StopReceiveLoopAsync().ConfigureAwait(false);
        _connection = null;
        _receiveGate.Dispose();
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
            var nonce = NewNonce();
            LoginResult result = await _login!
                .SignInAsync(username, password, nonce, cancellationToken)
                .ConfigureAwait(false);
            if (result.ErrorCode != 0)
            {
                return ClientCommandResult.Fail(Describe((AccountError)result.ErrorCode));
            }

            var credential = new ConnectTokenCredential(
                result.ConnectToken,
                result.ClientToServerRootKey,
                result.ServerToClientRootKey);

            CancellationToken lifetime = EnsureLifetime().Token;
            _session.Fire(ClientSessionEvent.Connect, _clock());
            try
            {
                _connection = await _connections.ConnectAsync(credential, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
                return ClientCommandResult.Fail("The server is unreachable: " + exception.Message);
            }

            _session.Fire(ClientSessionEvent.Connected, _clock());
            _handshake = new ClientHandshake(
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

            HandshakeStep begin = _handshake.Begin();
            EnsureAccepted(begin, "the handshake could not start");

            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(MessageIds.ClientHello, _handshake.CreateHello(), deadline.Token).ConfigureAwait(false);
            ServerHello hello = await ReadAsync<ServerHello>(MessageIds.ServerHello, deadline.Token)
                .ConfigureAwait(false);
            HandshakeStep accepted = _handshake.AcceptServerHello(
                hello,
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(accepted, "the server hello was refused");
            KeepClock(hello);

            AuthResult auth = await ReadAsync<AuthResult>(MessageIds.AuthResult, deadline.Token).ConfigureAwait(false);
            HandshakeStep credentials = _handshake.AcceptAuthResult(auth, _clock(), long.MaxValue);
            EnsureAccepted(credentials, "the credentials were refused");

            _session.Fire(ClientSessionEvent.HandshakeSucceeded, _clock());
            if (_session.Fire(ClientSessionEvent.Authenticated, _clock()).Terminated)
            {
                return ClientCommandResult.Fail("The server rejected the session.");
            }

            ReadCharacters(auth.Characters);
            _rememberedUsername = username;
            _rememberedPassword = password;
            return ClientCommandResult.Ok();
        }
        catch (LoginEndpointException exception)
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Fail(exception.Message);
        }
        catch (ClientProtocolException exception)
        {
            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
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
                    NewNonce(),
                    cancellationToken)
                .ConfigureAwait(false);
            if (result.ErrorCode != 0)
            {
                return ClientCommandResult.Fail(Describe((AccountError)result.ErrorCode));
            }

            await DisconnectAsync(cancellationToken).ConfigureAwait(false);
            _rememberedPassword = null;
            return ClientCommandResult.Ok();
        }
        catch (LoginEndpointException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    private void StartReceiveLoop()
    {
        if (_receiveLoop is not null)
        {
            return;
        }

        CancellationToken token = EnsureLifetime().Token;
        _receiveLoop = Task.Run(() => ReceiveLoopAsync(token));
    }

    private async Task ReceiveLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && _connection is not null)
            {
                ClientReceiveResult received;
                try
                {
                    received = await _connection.ReceiveAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception)
                {
                    _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
                    return;
                }

                if (!received.Success)
                {
                    // The transport closed. The host observes the session state on its next pump and can
                    // offer a reconnect; the loop never throws across a thread boundary.
                    _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
                    return;
                }

                await _receiveGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    lock (_inbound)
                    {
                        if (received.Frame.TransportChannel == ChannelKind.Snapshots)
                        {
                            // Snapshots are state: the newest one supersedes every older one, so a slow
                            // frame coalesces instead of dropping the newest snapshot.
                            if (_pendingSnapshot is not null)
                            {
                                _coalescedSnapshots++;
                            }

                            _pendingSnapshot = received.Frame;
                            continue;
                        }

                        // A slow UI frame must not grow control traffic without bound. Control facts are
                        // ordered and normally small, so the oldest is dropped rather than the newest.
                        if (_inbound.Count >= 256)
                        {
                            _inbound.Dequeue();
                            _decodeFailures++;
                        }

                        _inbound.Enqueue(received.Frame);
                    }
                }
                finally
                {
                    _receiveGate.Release();
                }
            }
        }
        finally
        {
            _receiveLoop = null;
        }
    }

    private void ApplySnapshot(ReadOnlyMemory<byte> payload, bool keyframeResponse = false)
    {
        if (!_session.CanApplySnapshots)
        {
            return;
        }

        if (_handshake is { State: ClientHandshakeState.AwaitingZoneReady })
        {
            HandshakeStep completed = _handshake.AcceptZoneData(_clock());
            if (completed.Action == HandshakeAction.Reject)
            {
                _decodeFailures++;
                return;
            }
        }

        SnapshotReadResult decoded = SnapshotCodec.Read(new ReadOnlySequence<byte>(payload));
        if (!decoded.Success)
        {
            _decodeFailures++;
            return;
        }

        // A snapshot-channel keyframe announces a warp, and so does a reliable keyframe response whose
        // header is a keyframe of another zone: all keyframes travel on the reliable ordered bulk stream,
        // so a stale response for a previous zone is always ordered before the warp keyframe and can
        // never switch the client back. A delta or a same-zone response keeps the strict response path.
        Guid previousZone = _zone;
        bool keyframeAnnouncesZone =
            decoded.Header.Zone != new ZoneId(_zone)
            && (decoded.Header.Flags & SnapshotFlags.Keyframe) != 0;
        SnapshotSyncResult result = keyframeResponse && !keyframeAnnouncesZone
            ? _runtime.ApplyKeyframeResponse(decoded)
            : _runtime.ApplySnapshot(decoded);
        _zone = _runtime.Synchronizer.Zone.Value;
        _snapshotCount++;

        if (_zone != previousZone)
        {
            _recentMoveFrames.Clear();
            _lastMoveAckSequence = 0;
        }
        else if (result.AckInputSequence != 0
            && (_lastMoveAckSequence == 0 || IsNewerSequence(result.AckInputSequence, _lastMoveAckSequence)))
        {
            _lastMoveAckSequence = result.AckInputSequence;
            _recentMoveFrames.RemoveAll(entry => !IsNewerSequence(entry.Sequence, _lastMoveAckSequence));
        }

        if (result.RequiresKeyframe)
        {
            RequestKeyframe();
        }
        else if (result.Applied)
        {
            AcknowledgeSnapshot(decoded.Header.Zone, result.SnapshotSequence);
        }
    }

    private void AcknowledgeSnapshot(ZoneId zone, uint sequence)
    {
        if (_connection is not null && _session.IsActive)
        {
            _ = SendAcknowledgementAsync(new SnapshotAck(zone.Value, sequence));
        }
    }

    private async Task SendAcknowledgementAsync(SnapshotAck acknowledgement)
    {
        try
        {
            await SendAsync(MessageIds.SnapshotAck, acknowledgement, EnsureLifetime().Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A lost acknowledgement costs nothing but bandwidth: the next one supersedes it.
        }
    }

    private void RequestKeyframe()
    {
        if (_connection is null || !_session.IsActive)
        {
            return;
        }

        var payload = new ArrayBufferWriter<byte>(KeyframeCodec.RequestSize);
        KeyframeCodec.WriteRequest(payload, _runtime.Synchronizer.CreateKeyframeRequest());

        _ = SendKeyframeRequestAsync(payload.WrittenMemory);
    }

    private async Task SendKeyframeRequestAsync(ReadOnlyMemory<byte> payload)
    {
        try
        {
            await _connection!.SendControlAsync(MessageIds.KeyframeRequest, payload, EnsureLifetime().Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _decodeFailures++;
        }
    }

    private void ApplyControl(ClientInboundFrame frame)
    {
        switch (frame.MessageId)
        {
            case MessageIds.CommandRejected:
                if (TryRead<CommandRejected>(frame, out CommandRejected rejection))
                {
                    _runtime.ApplyCommandRejection(
                        new CryBits.Contracts.Events.CommandRejectedEvent(
                            EntityHandle.None,
                            rejection.Sequence,
                            rejection.Reason,
                            new CryBits.Core.Time.Tick((long)rejection.Tick)));
                    _eventCount++;
                }

                break;

            case MessageIds.KeyframeResponse:
                {
                    KeyframeResponseReadResult keyframe =
                        KeyframeCodec.ReadResponse(new ReadOnlySequence<byte>(frame.Payload));

                    if (keyframe.Success && keyframe.Response.Payload.Length > 0)
                    {
                        ApplySnapshot(keyframe.Response.Payload, keyframeResponse: true);
                    }
                    else
                    {
                        _decodeFailures++;
                    }

                    break;
                }

            case MessageIds.ChatMessage:
                if (TryRead<ChatMessage>(frame, out ChatMessage chat))
                {
                    _runtime.Publish(
                        ClientEvent.Chat(
                            chat.Tick,
                            KeyFor(chat.Sender),
                            chat.Channel,
                            chat.Message));
                    _eventCount++;
                }

                break;

            case MessageIds.EventCue:
                if (TryRead<EventCue>(frame, out EventCue cue))
                {
                    _runtime.Publish(ClientEvent.EventCue(
                        cue.Tick,
                        KeyFor(cue.Entity),
                        cue.EventId,
                        cue.Page,
                        cue.Step,
                        cue.Values.Length == 0 ? [] : [.. cue.Values.Split(EventCue.Separator)]));
                    _eventCount++;
                }

                break;

            case MessageIds.ItemPickedUp:
                if (TryRead<ItemPickedUp>(frame, out ItemPickedUp picked))
                {
                    _runtime.Publish(ClientEvent.PickUp(picked.Tick, KeyFor(picked.Entity)));
                    _eventCount++;
                }

                break;

            case MessageIds.VisualCue:
                if (TryRead<VisualCue>(frame, out VisualCue visual))
                {
                    _runtime.Publish(ClientEvent.VisualCue(
                        visual.Tick,
                        visual.Entity == 0 ? EntityKey.Empty : KeyFor(visual.Entity),
                        new ContentId<VisualEffectDefinition>(visual.Visual),
                        new WorldPosition(visual.X, visual.Y),
                        visual.From == 0 ? EntityKey.Empty : KeyFor(visual.From),
                        visual.OnBlow,
                        visual.Swing));
                    _eventCount++;
                }

                break;

            case MessageIds.SpellNotice:
                if (TryRead<SpellNotice>(frame, out SpellNotice spell))
                {
                    _runtime.Publish(
                        ClientEvent.Spell(
                            spell.Tick,
                            KeyFor(spell.Caster),
                            spell.Target == 0 ? EntityKey.Empty : KeyFor(spell.Target),
                            spell.SpellId,
                            (SpellEventKind)spell.Kind));
                    _eventCount++;
                }

                break;

            case MessageIds.DamageDealt:
                if (TryRead<DamageDealt>(frame, out DamageDealt damage))
                {
                    _runtime.Publish(
                        ClientEvent.Damage(
                            damage.Tick,
                            KeyFor(damage.Attacker),
                            KeyFor(damage.Victim),
                            damage.Amount,
                            damage.Critical,
                            damage.Outcome,
                            damage.ShieldAbsorbed,
                            damage.Source));
                    _eventCount++;
                }

                break;

            case MessageIds.EntityDied:
                if (TryRead<EntityDied>(frame, out EntityDied died))
                {
                    _runtime.Publish(
                        ClientEvent.EntityDied(
                            died.Tick,
                            KeyFor(died.Entity),
                            died.Killer is { } killer ? KeyFor(killer) : EntityKey.Empty));
                    _eventCount++;
                }

                break;

            case MessageIds.ExperienceAwarded:
                if (TryRead<ExperienceAwarded>(frame, out ExperienceAwarded award))
                {
                    _runtime.Publish(
                        ClientEvent.Experience(
                            award.Tick,
                            KeyFor(award.Entity),
                            (int)Math.Clamp(award.Amount, int.MinValue, int.MaxValue)));
                    _eventCount++;
                }

                break;

            case MessageIds.LevelUp:
                if (TryRead<LevelUp>(frame, out LevelUp level))
                {
                    _runtime.Publish(ClientEvent.LevelUp(level.Tick, KeyFor(level.Entity), level.NewLevel));
                    _eventCount++;
                }

                break;

            case MessageIds.PartyChanged:
                if (TryRead<PartyChanged>(frame, out PartyChanged party))
                {
                    _runtime.Publish(
                        ClientEvent.Party(
                            party.Tick,
                            new EntityKey(party.Entity),
                            party.Kind,
                            new EntityKey(party.Leader)));
                    _eventCount++;
                }

                break;

            case MessageIds.PartyRoster:
                if (TryRead<PartyRoster>(frame, out PartyRoster roster))
                {
                    var members = System.Collections.Immutable.ImmutableArray.CreateBuilder<ClientPartyMember>(
                        roster.Members.IsDefault ? 0 : roster.Members.Length);
                    if (!roster.Members.IsDefault)
                    {
                        for (var index = 0; index < roster.Members.Length; index++)
                        {
                            PartyMember member = roster.Members[index];
                            members.Add(new ClientPartyMember(
                                new EntityKey(member.Character),
                                member.Name ?? string.Empty,
                                member.Hp,
                                member.MaxHp));
                        }
                    }

                    _runtime.Publish(
                        ClientEvent.PartyRoster(
                            roster.Tick,
                            new EntityKey(roster.Leader),
                            members.ToImmutable()));
                    _eventCount++;
                }

                break;

            case MessageIds.MapExplored:
                if (TryRead<MapExplored>(frame, out MapExplored explored))
                {
                    _runtime.Publish(ClientEvent.Explored(new MapId(explored.Map), explored.Chunks));
                }

                break;

            case MessageIds.MapMarks:
                if (TryRead<MapMarks>(frame, out MapMarks marks))
                {
                    _runtime.Publish(ClientEvent.MapMarked(
                        marks.Tick,
                        new MapId(marks.Map),
                        marks.Marks.IsDefault ? [] : marks.Marks));
                    _eventCount++;
                }

                break;

            case MessageIds.TradeUpdated:
                if (TryRead<TradeUpdated>(frame, out TradeUpdated tradeUpdate))
                {
                    var own = System.Collections.Immutable.ImmutableArray.CreateBuilder<ClientTradeOffer>(
                        tradeUpdate.OwnOffers.IsDefault ? 0 : tradeUpdate.OwnOffers.Length);
                    if (!tradeUpdate.OwnOffers.IsDefault)
                    {
                        for (var index = 0; index < tradeUpdate.OwnOffers.Length; index++)
                        {
                            TradeOfferSnapshot offer = tradeUpdate.OwnOffers[index];
                            own.Add(new ClientTradeOffer(
                                offer.InventorySlot,
                                new ContentId<ItemDefinition>(offer.Item),
                                offer.Amount));
                        }
                    }

                    var partner = System.Collections.Immutable.ImmutableArray.CreateBuilder<ClientTradeOffer>(
                        tradeUpdate.PartnerOffers.IsDefault ? 0 : tradeUpdate.PartnerOffers.Length);
                    if (!tradeUpdate.PartnerOffers.IsDefault)
                    {
                        for (var index = 0; index < tradeUpdate.PartnerOffers.Length; index++)
                        {
                            TradeOfferSnapshot offer = tradeUpdate.PartnerOffers[index];
                            partner.Add(new ClientTradeOffer(
                                offer.InventorySlot,
                                new ContentId<ItemDefinition>(offer.Item),
                                offer.Amount));
                        }
                    }

                    _runtime.Publish(
                        ClientEvent.TradeUpdated(
                            tradeUpdate.Tick,
                            _localPlayer.Key,
                            new EntityKey(tradeUpdate.Partner),
                            tradeUpdate.Change,
                            tradeUpdate.Version,
                            tradeUpdate.OwnConfirmed,
                            tradeUpdate.PartnerConfirmed,
                            own.ToImmutable(),
                            partner.ToImmutable()));
                    _eventCount++;
                }

                break;

            case MessageIds.TradeCommitted:
                if (TryRead<TradeCommitted>(frame, out TradeCommitted trade))
                {
                    _runtime.Publish(
                        ClientEvent.Trade(trade.Tick, KeyFor(trade.A), KeyFor(trade.B)));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopOpened:
                if (TryRead<ShopOpened>(frame, out ShopOpened opened))
                {
                    _runtime.Publish(ClientEvent.ShopOpened(opened.Tick, KeyFor(opened.Entity), new ContentId<ShopDefinition>(opened.Shop)));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopClosed:
                if (TryRead<ShopClosed>(frame, out ShopClosed closed))
                {
                    _runtime.Publish(ClientEvent.ShopClosed(closed.Tick, KeyFor(closed.Entity)));
                    _eventCount++;
                }

                break;

            case MessageIds.DialogueShown:
                if (TryRead<DialogueShown>(frame, out DialogueShown shown))
                {
                    _runtime.Publish(
                        ClientEvent.DialogueShown(
                            shown.Tick,
                            KeyFor(shown.Entity),
                            new ContentId<NpcDefinition>(shown.Speaker),
                            new ContentId<DialogueDefinition>(shown.Dialogue),
                            shown.Node,
                            shown.Choices));
                    _eventCount++;
                }

                break;

            case MessageIds.DialogueClosed:
                if (TryRead<DialogueClosed>(frame, out DialogueClosed dialogueClosed))
                {
                    _runtime.Publish(ClientEvent.DialogueClosed(dialogueClosed.Tick, KeyFor(dialogueClosed.Entity)));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopPurchase:
                if (TryRead<ShopPurchase>(frame, out ShopPurchase purchase))
                {
                    _runtime.Publish(
                        ClientEvent.Shop(
                            purchase.Tick,
                            KeyFor(purchase.Entity),
                            new ContentId<ItemDefinition>(purchase.Item),
                            purchase.Amount,
                            purchase.TotalPrice,
                            bought: true));
                    _eventCount++;
                }

                break;

            case MessageIds.ShopSale:
                if (TryRead<ShopSale>(frame, out ShopSale sale))
                {
                    _runtime.Publish(
                        ClientEvent.Shop(
                            sale.Tick,
                            KeyFor(sale.Entity),
                            new ContentId<ItemDefinition>(sale.Item),
                            sale.Amount,
                            sale.TotalPrice,
                            bought: false));
                    _eventCount++;
                }

                break;

            case MessageIds.AdminCommandResult:
                if (TryRead<AdminCommandResult>(frame, out AdminCommandResult adminResult))
                {
                    var adminText = string.IsNullOrEmpty(adminResult.Message)
                        ? (adminResult.ErrorCode == 0
                            ? "Administrative command accepted."
                            : "Administrative command failed with code " + adminResult.ErrorCode + ".")
                        : adminResult.Message;
                    _runtime.Publish(
                        ClientEvent.Chat(
                            0,
                            EntityKey.Empty,
                            ChatChannel.System,
                            adminText));
                    _eventCount++;
                }

                break;

            case MessageIds.ProtocolError:
                if (TryRead<ProtocolError>(frame, out ProtocolError error))
                {
                    ServerError = (ProtocolErrorCode)error.Code;
                    _runtime.Publish(
                        ClientEvent.Chat(
                            0,
                            EntityKey.Empty,
                            ChatChannel.System,
                            "The server reported protocol error " + error.Code + "."));
                    _eventCount++;
                }

                break;

            case MessageIds.ModuleEvent:
                if (_modules is not null && TryRead<ModuleEvent>(frame, out ModuleEvent module))
                {
                    if (module.Audience is not (ModuleEventAudience.Zone or ModuleEventAudience.Player))
                    {
                        _decodeFailures++;
                        break;
                    }

                    if (_modules.Events.TryDecode(module.Contract, module.Payload.Span, null, out object? decoded)
                        && decoded is not null)
                    {
                        var sink = new ModuleEventSink(
                            this,
                            module.Tick,
                            module.Audience == ModuleEventAudience.Player ? KeyFor(module.Target) : EntityKey.Empty);
                        try
                        {
                            if (!_modules.TryHandleEvent(decoded, sink))
                            {
                                sink.Log(decoded.ToString() ?? "Module event");
                            }
                        }
                        catch (Exception failure)
                        {
                            // A handler with a bad translated format must not end the game.
                            sink.Log($"A module could not show an event: {failure.Message}");
                        }

                        _eventCount++;
                    }
                    else
                    {
                        _decodeFailures++;
                    }
                }

                break;

            default:
                // Facts the UI does not model yet (item used/equipped/dropped, respawn) are ignored rather than failing the frame. The four social channels the shell
                // renders (damage, level-up, party, trade, shop) are mapped above.
                break;
        }
    }

    private sealed class ModuleEventSink(LiveClientSession session, ulong tick, EntityKey subject) : IClientEventSink
    {
        public void Log(string message) =>
            session._runtime.Publish(
                ClientEvent.Chat(tick, subject, ChatChannel.System, message));

        public string Text(LocalizationKey key) =>
            session._activeContent.Snapshot?.Localization.Get(key) is { Length: > 0 } text ? text : key.Value;

        public string NameOf<T>(ContentId<T> id)
            where T : Definition<T> =>
            session._activeContent.Snapshot?.Definitions.Get<T>().TryGet(id, out var definition) == true
                ? Text(definition.Name)
                : id.Value.ToString("D");
    }

    private EntityKey KeyFor(uint wireAlias) =>
        _runtime.Synchronizer.World.TryGet(new WireEntityId(wireAlias), out ReplicaEntity? entity)
            ? entity.Key
            : EntityKey.Empty;

    private bool TryRead<T>(ClientInboundFrame frame, out T message)
        where T : struct
    {
        if (MessageRegistry.TryRead(frame.MessageId, frame.Payload.Span, out object? decoded)
            && decoded is T typed)
        {
            message = typed;
            return true;
        }

        _decodeFailures++;
        message = default;
        return false;
    }

    private async Task SendAsync<T>(ushort messageId, T message, CancellationToken ct)
        where T : struct
    {
        if (_connection is null)
        {
            throw new ClientProtocolException("The client connection is not open.");
        }

        var payload = new ArrayBufferWriter<byte>(64);
        if (!MessageRegistry.TryWrite(messageId, message, payload))
        {
            throw new ClientProtocolException("The client could not encode message " + messageId + ".");
        }

        await _connection.SendControlAsync(messageId, payload.WrittenMemory, ct).ConfigureAwait(false);
    }

    private async Task<T> ReadAsync<T>(ushort messageId, CancellationToken ct)
        where T : struct
    {
        if (_connection is null)
        {
            throw new ClientProtocolException("The client connection is not open.");
        }

        while (true)
        {
            ClientReceiveResult received = await _connection.ReceiveAsync(ct).ConfigureAwait(false);
            if (!received.Success)
            {
                throw new ClientProtocolException("The server closed the connection: " + received.Error);
            }

            if (received.Frame.MessageId == MessageIds.ProtocolError
                && TryRead<ProtocolError>(received.Frame, out ProtocolError error))
            {
                throw new ClientProtocolException(
                    "The server rejected the session with protocol error " + error.Code + ": " + error.Detail);
            }

            if (received.Frame.MessageId == messageId
                && MessageRegistry.TryRead(messageId, received.Frame.Payload.Span, out object? decoded)
                && decoded is T typed)
            {
                return typed;
            }
        }
    }

    private CancellationTokenSource EnsureLifetime()
    {
        // Every connection attempt owns a fresh lifetime. Cancelling the previous attempt must never
        // poison a later login or reconnect.
        return _lifetime ??= new CancellationTokenSource();
    }

    private async Task StopReceiveLoopAsync()
    {
        CancellationTokenSource? lifetime = _lifetime;
        _lifetime = null;

        if (lifetime is not null)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
        }

        if (_receiveLoop is not null)
        {
            try
            {
                await _receiveLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The loop ends by cancellation.
            }

            _receiveLoop = null;
        }

        lifetime?.Dispose();
    }

    private CancellationTokenSource CreateDeadline(CancellationToken ct)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, EnsureLifetime().Token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(_options.Connection.ProtocolHandshakeTimeoutMilliseconds));
        return deadline;
    }

    private static void EnsureAccepted(in HandshakeStep step, string detail)
    {
        if (step.Action is HandshakeAction.Reject or HandshakeAction.Terminated)
        {
            throw new ClientProtocolException(
                detail + ": " + (step.Error?.Detail ?? "the peer ended the handshake"));
        }
    }

    private static bool IsNewerSequence(uint candidate, uint reference) =>
        unchecked((int)(candidate - reference)) > 0;

    private static Guid NewNonce()
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return new Guid(bytes);
    }
}
