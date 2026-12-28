using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Messages;
using CryBits.Networking.Security;
using CryBits.Networking.Versioning;
using CryBits.Server.Admin;
using CryBits.Server.Sessions;
using CryBits.Server.Setup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Accounts;

/// <summary>The login listener seam owned by the server runtime.</summary>
public interface IServerLoginEndpoint : IAsyncDisposable
{
    /// <summary>The bound login address after <see cref="StartAsync"/>, or <see langword="null"/>.</summary>
    TransportAddress? LocalAddress { get; }

    /// <summary>The login certificate SHA-256 fingerprint, or <see langword="null"/> before start.</summary>
    string? Fingerprint { get; }

    /// <summary>Resolves the certificate, binds the socket and starts accepting connections.</summary>
    /// <param name="publicGameEndpoint">The configured public game endpoint returned in <c>LoginResult</c>.</param>
    /// <param name="ct">Cancels startup.</param>
    ValueTask StartAsync(TransportAddress publicGameEndpoint, CancellationToken ct);

    /// <summary>Stops accepting and cancels open login requests.</summary>
    Task StopAsync(CancellationToken ct = default);
}

/// <summary>
/// The in-process TLS 1.3 login endpoint.
/// </summary>
/// <remarks>
/// <para>
/// One TLS connection handles one purpose and closes: a sign-in ends after <c>Authenticate</c> and
/// <c>LoginResult</c>; an account action is one <c>AccountActionAuthenticate</c> followed by one
/// <c>ChangePassword</c> or <c>DeleteAccount</c>; a recovery connection handles one sign-up or recovery
/// message. No password, recovery code, token or root key is logged.
/// </para>
/// <para>
/// The listener validates the certificate at startup, uses TLS 1.3 only with resumption disabled,
/// bounds concurrent and per-address connections, and enforces handshake and request deadlines.
/// </para>
/// </remarks>
public sealed class LoginEndpoint : IServerLoginEndpoint
{
    private readonly ServerOptions _options;
    private readonly ConnectTokenAuthority _authority;
    private readonly IAuthenticationService _authentication;
    private readonly IRegistrationService? _registration;
    private readonly IAccountRecoveryService? _recovery;
    private readonly IBanService? _bans;
    private readonly GameModel? _game;
    private readonly TimeProvider _timeProvider;
#pragma warning disable IDE0052 // Injected server clock is not read; suspected wiring bug, kept for a separate ticket.
    private readonly IServerClock _clock;
#pragma warning restore IDE0052
    private readonly ILogger<LoginEndpoint> _logger;
    private readonly SemaphoreSlim _connectionBudget;
    private readonly AttemptLimiter _connectionsPerAddress;
    private readonly AttemptLimiter _tokensPerAccount;
    private readonly AttemptLimiter _tokensPerAddress;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _gate = new();

    private TcpListener? _listener;
    private Task? _acceptLoop;
    private LoginCertificateMaterial? _certificate;
    private TransportAddress? _publicGameEndpoint;
    private readonly Dictionary<string, int> _openByAddress = [];
    private bool _disposed;

    /// <summary>Creates the login endpoint graph node. It binds nothing until <see cref="StartAsync"/>.</summary>
    public LoginEndpoint(
        ServerOptions options,
        ConnectTokenAuthority authority,
        IAuthenticationService authentication,
        IRegistrationService? registration,
        IAccountRecoveryService? recovery,
        IBanService? bans,
        GameModel? game,
        TimeProvider timeProvider,
        IServerClock clock,
        ILogger<LoginEndpoint>? logger = null
    )
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _authentication = authentication ?? throw new ArgumentNullException(nameof(authentication));
        _registration = registration;
        _recovery = recovery;
        _bans = bans;
        _game = game;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger ?? NullLogger<LoginEndpoint>.Instance;

        var network = options.Network;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(network.MaxConcurrentLoginConnectionsPerAddress);
        _connectionBudget = new SemaphoreSlim(network.MaxConcurrentLoginConnections);
        _connectionsPerAddress = new AttemptLimiter(
            network.MaxLoginConnectionsPerAddressPerMinute,
            TimeSpan.FromMinutes(1),
            timeProvider
        );
        _tokensPerAccount = new AttemptLimiter(
            network.MaxTokenIssuancesPerAccountPerMinute,
            TimeSpan.FromMinutes(1),
            timeProvider
        );
        _tokensPerAddress = new AttemptLimiter(
            network.MaxTokenIssuancesPerAddressPerMinute,
            TimeSpan.FromMinutes(1),
            timeProvider
        );
    }

    /// <inheritdoc />
    public TransportAddress? LocalAddress { get; private set; }

    /// <inheritdoc />
    public string? Fingerprint => _certificate?.Fingerprint;

    /// <inheritdoc />
    public async ValueTask StartAsync(TransportAddress publicGameEndpoint, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var network = _options.Network;
        _publicGameEndpoint = publicGameEndpoint;

        _certificate = LoginCertificateProvider.Resolve(
            network,
            LoginCertificateProvider.IsLoopbackHost(network.ListenHost),
            _timeProvider,
            _logger
        );

        var address = ResolveBindAddress(network.EffectiveLoginHost);
        _listener = new TcpListener(address, network.LoginPort);
        try
        {
            _listener.Start();
        }
        catch (SocketException exception)
        {
            _listener.Dispose();
            _listener = null;
            _certificate?.Dispose();
            _certificate = null;
            throw new InvalidOperationException("The login listener could not bind its address.", exception);
        }

        LocalAddress = new TransportAddress(address.ToString(), ((IPEndPoint)_listener.LocalEndpoint).Port);
        _acceptLoop = AcceptLoopAsync(_lifetime.Token);
        LogClientCommand(publicGameEndpoint);
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken ct = default)
    {
        Task? loop;
        TcpListener? listener;
        lock (_gate)
        {
            if (_listener is null && _acceptLoop is null)
            {
                return;
            }

            loop = _acceptLoop;
            _acceptLoop = null;
            listener = _listener;
            _listener = null;
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        listener?.Dispose();

        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // A stop that cannot wait leaves the loop canceled and observed below.
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
        _certificate?.Dispose();
        _certificate = null;
        _lifetime.Dispose();
        _connectionBudget.Dispose();
    }

    private void LogClientCommand(TransportAddress game)
    {
        var command = string.Create(
            CultureInfo.InvariantCulture,
            $"CryBits.Client --game <game folder> --server {game.Host}:{game.Port}"
        );
        if (LocalAddress!.Value.Port != 7778)
        {
            command += " --login-port " + LocalAddress.Value.Port.ToString(CultureInfo.InvariantCulture);
        }

        if (_certificate!.Mode == LoginCertificateMode.Ca)
        {
            command += " --trust-ca";
        }
        else if (!LoginCertificateProvider.IsLoopbackHost(game.Host))
        {
            command += " --pin " + _certificate.Fingerprint;
        }

        _logger.LogInformation("Players join with: {ClientCommand}", command);
    }

    private static IPAddress ResolveBindAddress(string host)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            return literal;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return IPAddress.Loopback;
        }

        var resolved = Dns.GetHostAddresses(host);
        return resolved.Length > 0
            ? resolved[0]
            : throw new InvalidOperationException($"The login host '{host}' does not resolve.");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        var listener = _listener;
        if (listener is null)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                continue;
            }

            if (client.Client.RemoteEndPoint is not IPEndPoint remote)
            {
                client.Dispose();
                continue;
            }

            var canonical = CanonicalClientAddress.From(remote.Address);
            var addressKey = canonical.ToKey();
            if (!_connectionsPerAddress.TryTake(addressKey))
            {
                client.Dispose();
                continue;
            }

            if (!TryEnterAddress(addressKey))
            {
                client.Dispose();
                continue;
            }

            if (!_connectionBudget.Wait(0, CancellationToken.None))
            {
                ExitAddress(addressKey);
                client.Dispose();
                continue;
            }

            _ = HandleClientAsync(client, canonical, addressKey, ct);
        }
    }

    // One address must not hold every slot, whatever its rate.
    private bool TryEnterAddress(string addressKey)
    {
        lock (_openByAddress)
        {
            _openByAddress.TryGetValue(addressKey, out var open);
            if (open >= _options.Network.MaxConcurrentLoginConnectionsPerAddress)
            {
                return false;
            }

            _openByAddress[addressKey] = open + 1;
            return true;
        }
    }

    private void ExitAddress(string addressKey)
    {
        lock (_openByAddress)
        {
            if (_openByAddress[addressKey] <= 1)
            {
                _openByAddress.Remove(addressKey);
            }
            else
            {
                _openByAddress[addressKey]--;
            }
        }
    }

    private async Task HandleClientAsync(
        TcpClient client,
        CanonicalClientAddress canonicalAddress,
        string addressKey,
        CancellationToken lifetime
    )
    {
        var category = "accepted";
        try
        {
            using (client)
            {
                using var handshakeDeadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                handshakeDeadline.CancelAfter(TimeSpan.FromSeconds(_options.Network.LoginHandshakeTimeoutSeconds));

                await using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                var tls = new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate!.Certificate,
                    ClientCertificateRequired = false,
                    EnabledSslProtocols = LoginTlsProtocol.EnabledProtocols,
                    CipherSuitesPolicy = LoginTlsProtocol.CipherPolicy,
                    AllowTlsResume = false,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                };
                await ssl.AuthenticateAsServerAsync(tls, handshakeDeadline.Token).ConfigureAwait(false);
                if (!LoginTlsProtocol.IsAcceptable(ssl.SslProtocol))
                {
                    throw new AuthenticationException(
                        "The login connection did not negotiate the required TLS protocol."
                    );
                }

                using var requestDeadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                requestDeadline.CancelAfter(TimeSpan.FromSeconds(_options.Network.LoginRequestTimeoutSeconds));
                var connection = new LoginFrameConnection(ssl);
                category = await ProcessConnectionAsync(connection, canonicalAddress, addressKey, requestDeadline.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            category = "timeout";
        }
        catch (AuthenticationException)
        {
            category = "tls";
        }
        catch (IOException)
        {
            category = "io";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            category = "internal:" + exception.GetType().Name;
        }
        finally
        {
            _connectionBudget.Release();
            ExitAddress(addressKey);
            if (category is not "accepted" and not "completed")
            {
                _logger.LogDebug("Login connection ended with category {LoginCategory}.", category);
            }
        }
    }

    private async Task<string> ProcessConnectionAsync(
        LoginFrameConnection connection,
        CanonicalClientAddress canonicalAddress,
        string addressKey,
        CancellationToken ct
    )
    {
        var helloFrame = await connection.ReadAsync(ct).ConfigureAwait(false);
        if (
            helloFrame is not { } helloEnvelope
            || helloEnvelope.MessageId != MessageIds.LoginHello
            || helloEnvelope.Payload is not LoginHello hello
        )
        {
            await TrySendProtocolErrorAsync(
                    connection,
                    ProtocolErrorCode.InvalidState,
                    "The login connection must begin with LoginHello.",
                    ct
                )
                .ConfigureAwait(false);
            return "protocol";
        }

        var expectedContract = NetworkContract.HashFor(_game ?? RpgShared.Model);
        if (hello.Version.Major != ProtocolVersion.Current.Major)
        {
            await TrySendProtocolErrorAsync(
                    connection,
                    ProtocolErrorCode.VersionMismatch,
                    "The protocol version is not supported.",
                    ct
                )
                .ConfigureAwait(false);
            return "version";
        }

        if (hello.ContractHash != expectedContract)
        {
            await TrySendProtocolErrorAsync(
                    connection,
                    ProtocolErrorCode.SchemaMismatch,
                    "The client was built from another contract.",
                    ct
                )
                .ConfigureAwait(false);
            return "contract";
        }

        return hello.Purpose switch
        {
            LoginPurpose.SignIn => await ProcessSignInAsync(connection, canonicalAddress, addressKey, ct)
                .ConfigureAwait(false),
            LoginPurpose.AccountAction => await ProcessAccountActionAsync(connection, canonicalAddress, addressKey, ct)
                .ConfigureAwait(false),
            LoginPurpose.Recovery => await ProcessRecoveryAsync(connection, addressKey, ct).ConfigureAwait(false),
            _ => await RefusePurposeAsync(connection, ct).ConfigureAwait(false),
        };
    }

    private static async Task<string> RefusePurposeAsync(LoginFrameConnection connection, CancellationToken ct)
    {
        await TrySendProtocolErrorAsync(
                connection,
                ProtocolErrorCode.InvalidState,
                "The login purpose is not supported.",
                ct
            )
            .ConfigureAwait(false);
        return "purpose";
    }

    private async Task<string> ProcessSignInAsync(
        LoginFrameConnection connection,
        CanonicalClientAddress canonicalAddress,
        string addressKey,
        CancellationToken ct
    )
    {
        var frame = await connection.ReadAsync(ct).ConfigureAwait(false);
        if (
            frame is not { } request
            || request.MessageId != MessageIds.Authenticate
            || request.Payload is not Authenticate authenticate
        )
        {
            await TrySendProtocolErrorAsync(
                    connection,
                    ProtocolErrorCode.InvalidState,
                    "Sign-in expects Authenticate.",
                    ct
                )
                .ConfigureAwait(false);
            return "unexpected-message";
        }

        var authenticated = await _authentication
            .AuthenticateAsync(authenticate.Username, authenticate.Password, addressKey, ct)
            .ConfigureAwait(false);
        if (authenticated.IsFailure)
        {
            await WriteLoginFailureAsync(connection, AccountError.InvalidCredentials, authenticate.ClientNonce, ct)
                .ConfigureAwait(false);
            return "auth-refused";
        }

        var account = authenticated.Value.Account;
        if (
            _bans is not null
            && (
                await _bans.IsAddressBannedAsync(addressKey, ct).ConfigureAwait(false)
                || await _bans.IsAccountBannedAsync(account.Id, ct).ConfigureAwait(false)
            )
        )
        {
            await WriteLoginFailureAsync(connection, AccountError.InvalidCredentials, authenticate.ClientNonce, ct)
                .ConfigureAwait(false);
            return "banned";
        }

        if (!AccountStatusPolicy.IsActive(account.Status))
        {
            await WriteLoginFailureAsync(connection, AccountError.InvalidCredentials, authenticate.ClientNonce, ct)
                .ConfigureAwait(false);
            return "inactive";
        }

        var accountKey = account.Id.ToString("N", CultureInfo.InvariantCulture);
        if (!_tokensPerAccount.TryTake(accountKey) || !_tokensPerAddress.TryTake(addressKey))
        {
            await WriteLoginFailureAsync(connection, AccountError.TooManyAttempts, authenticate.ClientNonce, ct)
                .ConfigureAwait(false);
            return "quota";
        }

        var nowUtcMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        using var issued = _authority.Issue(account.Id, account.Version, canonicalAddress, nowUtcMs);
        var game = _publicGameEndpoint!.Value;
        var result = new LoginResult(
            0,
            account.Id,
            authenticate.ClientNonce,
            issued.Token,
            issued.ClientToServerRootKey,
            issued.ServerToClientRootKey,
            game.Host,
            (ushort)game.Port
        );
        await connection.WriteAsync(MessageIds.LoginResult, result, ct).ConfigureAwait(false);
        return "completed";
    }

    private static async Task WriteLoginFailureAsync(
        LoginFrameConnection connection,
        AccountError error,
        Guid clientNonce,
        CancellationToken ct
    )
    {
        var failure = new LoginResult(
            (ushort)error,
            Guid.Empty,
            clientNonce,
            ReadOnlyMemory<byte>.Empty,
            ReadOnlyMemory<byte>.Empty,
            ReadOnlyMemory<byte>.Empty,
            string.Empty,
            0
        );
        await connection.WriteAsync(MessageIds.LoginResult, failure, ct).ConfigureAwait(false);
    }

#pragma warning disable IDE0060 // Canonical address is not used on this path; suspected missing binding, kept for a separate ticket.
    private async Task<string> ProcessAccountActionAsync(
        LoginFrameConnection connection,
        CanonicalClientAddress canonicalAddress,
        string addressKey,
        CancellationToken ct
    )
    {
        var frame = await connection.ReadAsync(ct).ConfigureAwait(false);
        if (
            frame is not { } request
            || request.MessageId != MessageIds.AccountActionAuthenticate
            || request.Payload is not AccountActionAuthenticate authenticate
        )
        {
            await TrySendProtocolErrorAsync(
                    connection,
                    ProtocolErrorCode.InvalidState,
                    "An account action expects AccountActionAuthenticate.",
                    ct
                )
                .ConfigureAwait(false);
            return "unexpected-message";
        }

        var authenticated = await _authentication
            .AuthenticateAsync(authenticate.Username, authenticate.Password, addressKey, ct)
            .ConfigureAwait(false);
        if (authenticated.IsFailure)
        {
            await connection
                .WriteAsync(
                    MessageIds.AccountActionAuthenticated,
                    new AccountActionAuthenticated(
                        (ushort)AccountError.InvalidCredentials,
                        Guid.Empty,
                        authenticate.ClientNonce
                    ),
                    ct
                )
                .ConfigureAwait(false);
            return "auth-refused";
        }

        var account = authenticated.Value.Account;
        if (
            (
                _bans is not null
                && (
                    await _bans.IsAddressBannedAsync(addressKey, ct).ConfigureAwait(false)
                    || await _bans.IsAccountBannedAsync(account.Id, ct).ConfigureAwait(false)
                )
            ) || !AccountStatusPolicy.IsActive(account.Status)
        )
        {
            await connection
                .WriteAsync(
                    MessageIds.AccountActionAuthenticated,
                    new AccountActionAuthenticated(
                        (ushort)AccountError.InvalidCredentials,
                        Guid.Empty,
                        authenticate.ClientNonce
                    ),
                    ct
                )
                .ConfigureAwait(false);
            return "refused";
        }

        await connection
            .WriteAsync(
                MessageIds.AccountActionAuthenticated,
                new AccountActionAuthenticated(0, account.Id, authenticate.ClientNonce),
                ct
            )
            .ConfigureAwait(false);

        var actionFrame = await connection.ReadAsync(ct).ConfigureAwait(false);
        AccountError outcome;
        if (actionFrame is { MessageId: MessageIds.ChangePassword, Payload: ChangePassword change })
        {
            outcome = await ChangePasswordAsync(account.Id, change, addressKey, ct).ConfigureAwait(false);
        }
        else if (actionFrame is { MessageId: MessageIds.DeleteAccount, Payload: DeleteAccount delete })
        {
            outcome = await DeleteAccountAsync(account.Id, delete, addressKey, ct).ConfigureAwait(false);
        }
        else
        {
            await TrySendProtocolErrorAsync(
                    connection,
                    ProtocolErrorCode.InvalidState,
                    "An account action expects ChangePassword or DeleteAccount.",
                    ct
                )
                .ConfigureAwait(false);
            return "unexpected-message";
        }

        await connection
            .WriteAsync(MessageIds.AccountActionResult, new AccountActionResult((ushort)outcome), ct)
            .ConfigureAwait(false);
        return "completed";
    }
#pragma warning restore IDE0060

    private async Task<AccountError> ChangePasswordAsync(
        Guid accountId,
        ChangePassword change,
        string addressKey,
        CancellationToken ct
    )
    {
        if (_recovery is null)
        {
            return AccountError.Internal;
        }

        var result = await _recovery
            .ChangePasswordAsync(accountId, change.CurrentPassword, change.NewPassword, addressKey, ct)
            .ConfigureAwait(false);
        return result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error);
    }

    private async Task<AccountError> DeleteAccountAsync(
        Guid accountId,
        DeleteAccount delete,
        string addressKey,
        CancellationToken ct
    )
    {
        if (_recovery is null)
        {
            return AccountError.Internal;
        }

        var result = await _recovery
            .DeleteAccountAsync(accountId, delete.Password, addressKey, ct)
            .ConfigureAwait(false);
        return result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error);
    }

    private async Task<string> ProcessRecoveryAsync(
        LoginFrameConnection connection,
        string addressKey,
        CancellationToken ct
    )
    {
        var frame = await connection.ReadAsync(ct).ConfigureAwait(false);
        if (frame is not { } request)
        {
            return "completed";
        }

        switch (request)
        {
            case { MessageId: MessageIds.Register, Payload: Register register }:
                await WriteRegisterAsync(connection, register, addressKey, ct).ConfigureAwait(false);
                break;

            case { MessageId: MessageIds.RequestPasswordReset, Payload: RequestPasswordReset resetRequest }:
                await WritePasswordResetRequestedAsync(connection, resetRequest, addressKey, ct).ConfigureAwait(false);
                break;

            case { MessageId: MessageIds.ResetPassword, Payload: ResetPassword reset }:
                await WriteRecoveryAccountResultAsync(connection, reset, addressKey, ct).ConfigureAwait(false);
                break;

            case { MessageId: MessageIds.DeleteAccountWithToken, Payload: DeleteAccountWithToken delete }:
                await WriteRecoveryDeleteResultAsync(connection, delete, addressKey, ct).ConfigureAwait(false);
                break;

            default:
                await TrySendProtocolErrorAsync(
                        connection,
                        ProtocolErrorCode.InvalidState,
                        "The message is not a recovery message.",
                        ct
                    )
                    .ConfigureAwait(false);
                return "unexpected-message";
        }

        return "completed";
    }

    private async Task WriteRegisterAsync(
        LoginFrameConnection connection,
        Register register,
        string addressKey,
        CancellationToken ct
    )
    {
        var result = _registration is null
            ? RegistrationResult.Failed(AccountError.RegistrationClosed)
            : await _registration
                .RegisterAsync(register.Username, register.Password, addressKey, ct)
                .ConfigureAwait(false);
        await connection
            .WriteAsync(
                MessageIds.RegisterResult,
                new RegisterResult((ushort)result.Error, result.RecoveryCode ?? string.Empty),
                ct
            )
            .ConfigureAwait(false);
    }

    private async Task WritePasswordResetRequestedAsync(
        LoginFrameConnection connection,
        RequestPasswordReset request,
        string addressKey,
        CancellationToken ct
    )
    {
        if (_recovery is null)
        {
            await WritePasswordResetFailureAsync(connection, AccountError.Internal, ct).ConfigureAwait(false);
            return;
        }

        var result = await _recovery
            .RequestPasswordResetAsync(request.Username, request.RecoveryCode, addressKey, ct)
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            await WritePasswordResetFailureAsync(connection, RecoveryErrorMapping.ToAccountError(result.Error), ct)
                .ConfigureAwait(false);
            return;
        }

        await connection
            .WriteAsync(
                MessageIds.PasswordResetRequested,
                new PasswordResetRequested(
                    (ushort)AccountError.None,
                    result.Value.ResetToken,
                    result.Value.NewRecoveryCode
                ),
                ct
            )
            .ConfigureAwait(false);
    }

    private static Task WritePasswordResetFailureAsync(
        LoginFrameConnection connection,
        AccountError error,
        CancellationToken ct
    ) =>
        connection
            .WriteAsync(
                MessageIds.PasswordResetRequested,
                new PasswordResetRequested((ushort)error, string.Empty, string.Empty),
                ct
            )
            .AsTask();

    private async Task WriteRecoveryAccountResultAsync(
        LoginFrameConnection connection,
        ResetPassword reset,
        string addressKey,
        CancellationToken ct
    )
    {
        var error = AccountError.Internal;
        if (_recovery is not null)
        {
            var result = await _recovery
                .ResetPasswordAsync(reset.Username, reset.ResetToken, reset.NewPassword, addressKey, ct)
                .ConfigureAwait(false);
            error = result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error);
        }

        await connection
            .WriteAsync(MessageIds.AccountActionResult, new AccountActionResult((ushort)error), ct)
            .ConfigureAwait(false);
    }

    private async Task WriteRecoveryDeleteResultAsync(
        LoginFrameConnection connection,
        DeleteAccountWithToken delete,
        string addressKey,
        CancellationToken ct
    )
    {
        var error = AccountError.Internal;
        if (_recovery is not null)
        {
            var result = await _recovery
                .DeleteAccountWithTokenAsync(delete.Username, delete.ResetToken, addressKey, ct)
                .ConfigureAwait(false);
            error = result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error);
        }

        await connection
            .WriteAsync(MessageIds.AccountActionResult, new AccountActionResult((ushort)error), ct)
            .ConfigureAwait(false);
    }

    private static async Task TrySendProtocolErrorAsync(
        LoginFrameConnection connection,
        ProtocolErrorCode code,
        string detail,
        CancellationToken ct
    )
    {
        try
        {
            await connection
                .WriteAsync(MessageIds.ProtocolError, new ProtocolError((ushort)code, detail), ct)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The peer is already gone; the connection closes either way.
        }
    }
}
