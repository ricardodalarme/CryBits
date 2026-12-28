using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CryBits.Client.Startup;
using CryBits.Core.Hashing;
using CryBits.Networking.Messages;
using CryBits.Networking.Security;
using CryBits.Networking.Udp;

namespace CryBits.Client.Login;

/// <summary>The TLS login operations a client host can perform.</summary>
public interface IClientLogin
{
    /// <summary>Signs in and receives the single-use connect token and root keys.</summary>
    Task<LoginResult> SignInAsync(string username, string password, Guid clientNonce, CancellationToken ct);

    /// <summary>Creates an account.</summary>
    Task<RegisterResult> RegisterAsync(string username, string password, CancellationToken ct);

    /// <summary>Requests a password reset token.</summary>
    Task<PasswordResetRequested> RequestPasswordResetAsync(string username, string recoveryCode, CancellationToken ct);

    /// <summary>Sets a new password with a reset token.</summary>
    Task<AccountActionResult> ResetPasswordAsync(
        string username,
        string resetToken,
        string newPassword,
        CancellationToken ct
    );

    /// <summary>Changes the password of an account after proving the current one.</summary>
    Task<AccountActionResult> ChangePasswordAsync(
        string username,
        string currentPassword,
        string newPassword,
        Guid clientNonce,
        CancellationToken ct
    );

    /// <summary>Deletes an account after proving its current password.</summary>
    Task<AccountActionResult> DeleteAccountAsync(
        string username,
        string password,
        Guid clientNonce,
        CancellationToken ct
    );

    /// <summary>Deletes an account using a single-use reset token.</summary>
    Task<AccountActionResult> DeleteAccountWithTokenAsync(string username, string resetToken, CancellationToken ct);
}

/// <summary>Creates login clients for one connection configuration.</summary>
public interface IClientLoginFactory
{
    /// <summary>Creates a login client for a client build.</summary>
    /// <param name="contractHash">The client's contract hash.</param>
    /// <param name="clientVersion">The human-readable client build string.</param>
    /// <returns>The login client.</returns>
    IClientLogin CreateLogin(ContentHash contractHash, string clientVersion);
}

/// <summary>
/// The TLS 1.3 login client with explicit Ca/Pinned trust and no trust on first use.
/// </summary>
/// <remarks>
/// <para>
/// The certificate is checked before any LoginHello or credential bytes are written. In Pinned mode a
/// first connection captures the presented leaf and rejects it; the owner-entered 64-hex fingerprint
/// must match the presented leaf exactly before the pin is stored, and then a fresh connection runs
/// with the saved pin. A missing, mismatched or cancelled pin stores nothing.
/// </para>
/// <para>
/// Ca mode validates the chain, hostname and online revocation and never creates a pin. Neither mode
/// falls back to the other. Resumption is disabled and only TLS 1.3 is offered.
/// </para>
/// </remarks>
public sealed class TlsLoginClient : IClientLogin
{
    private static readonly ProtocolVersion Version = ProtocolVersion.Current;

    private readonly ClientConnectionOptions _options;
    private readonly LoginTrustStore _store;
    private readonly ContentHash _contractHash;
    private readonly string _clientVersion;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates a login client.</summary>
    /// <param name="options">The connection options with login host, port and trust settings.</param>
    /// <param name="store">The trust/pin store shared for the process or configuration.</param>
    /// <param name="contractHash">The client's contract hash.</param>
    /// <param name="clientVersion">The client build string.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    public TlsLoginClient(
        ClientConnectionOptions options,
        LoginTrustStore store,
        ContentHash contractHash,
        string clientVersion,
        TimeProvider? timeProvider = null
    )
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _contractHash = contractHash;
        _clientVersion = clientVersion;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<LoginResult> SignInAsync(string username, string password, Guid clientNonce, CancellationToken ct) =>
        ExecuteAsync<LoginResult>(
            LoginPurpose.SignIn,
            (frames, token) =>
                frames.WriteAsync(MessageIds.Authenticate, new Authenticate(username, password, clientNonce), token),
            MessageIds.LoginResult,
            ct
        );

    /// <inheritdoc />
    public Task<RegisterResult> RegisterAsync(string username, string password, CancellationToken ct) =>
        ExecuteAsync<RegisterResult>(
            LoginPurpose.Recovery,
            (frames, token) => frames.WriteAsync(MessageIds.Register, new Register(username, password), token),
            MessageIds.RegisterResult,
            ct
        );

    /// <inheritdoc />
    public Task<PasswordResetRequested> RequestPasswordResetAsync(
        string username,
        string recoveryCode,
        CancellationToken ct
    ) =>
        ExecuteAsync<PasswordResetRequested>(
            LoginPurpose.Recovery,
            (frames, token) =>
                frames.WriteAsync(
                    MessageIds.RequestPasswordReset,
                    new RequestPasswordReset(username, recoveryCode),
                    token
                ),
            MessageIds.PasswordResetRequested,
            ct
        );

    /// <inheritdoc />
    public Task<AccountActionResult> ResetPasswordAsync(
        string username,
        string resetToken,
        string newPassword,
        CancellationToken ct
    ) =>
        ExecuteAsync<AccountActionResult>(
            LoginPurpose.Recovery,
            (frames, token) =>
                frames.WriteAsync(
                    MessageIds.ResetPassword,
                    new ResetPassword(username, resetToken, newPassword),
                    token
                ),
            MessageIds.AccountActionResult,
            ct
        );

    /// <inheritdoc />
    public Task<AccountActionResult> ChangePasswordAsync(
        string username,
        string currentPassword,
        string newPassword,
        Guid clientNonce,
        CancellationToken ct
    ) =>
        ExecuteAccountActionAsync(
            username,
            currentPassword,
            clientNonce,
            (frames, token) =>
                frames.WriteAsync(MessageIds.ChangePassword, new ChangePassword(currentPassword, newPassword), token),
            ct
        );

    /// <inheritdoc />
    public Task<AccountActionResult> DeleteAccountAsync(
        string username,
        string password,
        Guid clientNonce,
        CancellationToken ct
    ) =>
        ExecuteAccountActionAsync(
            username,
            password,
            clientNonce,
            (frames, token) => frames.WriteAsync(MessageIds.DeleteAccount, new DeleteAccount(password), token),
            ct
        );

    /// <inheritdoc />
    public Task<AccountActionResult> DeleteAccountWithTokenAsync(
        string username,
        string resetToken,
        CancellationToken ct
    ) =>
        ExecuteAsync<AccountActionResult>(
            LoginPurpose.Recovery,
            (frames, token) =>
                frames.WriteAsync(
                    MessageIds.DeleteAccountWithToken,
                    new DeleteAccountWithToken(username, resetToken),
                    token
                ),
            MessageIds.AccountActionResult,
            ct
        );

    private async Task<T> ExecuteAsync<T>(
        LoginPurpose purpose,
        Func<ClientLoginFrames, CancellationToken, ValueTask> writeRequest,
        ushort expectedResponseId,
        CancellationToken ct
    )
    {
        using var deadline = CreateDeadline(ct);
        var targetHost = string.IsNullOrWhiteSpace(_options.LoginHost) ? _options.Host : _options.LoginHost.Trim();
        var port = _options.LoginPort;
        var endpointKey = LoginTrustStore.CanonicalEndpointKey(targetHost, port);

        return await WithValidatedConnectionAsync(
                targetHost,
                port,
                endpointKey,
                async stream =>
                {
                    var frames = new ClientLoginFrames(stream);
                    await frames
                        .WriteAsync(
                            MessageIds.LoginHello,
                            new LoginHello(Version, _contractHash, _clientVersion, purpose),
                            deadline.Token
                        )
                        .ConfigureAwait(false);
                    await writeRequest(frames, deadline.Token).ConfigureAwait(false);
                    var response = await frames.ReadAsync(deadline.Token).ConfigureAwait(false);
                    if (response is not { } reply)
                    {
                        throw new LoginEndpointException(
                            LoginEndpointErrorCode.Protocol,
                            "The login server closed the connection before answering."
                        );
                    }

                    if (reply.MessageId == MessageIds.ProtocolError && reply.Payload is ProtocolError protocolError)
                    {
                        throw new LoginEndpointException(
                            LoginEndpointErrorCode.Protocol,
                            "The login server refused the request ("
                                + protocolError.Code.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                + ")."
                        );
                    }

                    if (reply.MessageId != expectedResponseId)
                    {
                        throw new LoginEndpointException(
                            LoginEndpointErrorCode.Protocol,
                            "The login server sent an unexpected answer."
                        );
                    }

                    return (T)reply.Payload;
                },
                deadline.Token
            )
            .ConfigureAwait(false);
    }

    private async Task<AccountActionResult> ExecuteAccountActionAsync(
        string username,
        string password,
        Guid clientNonce,
        Func<ClientLoginFrames, CancellationToken, ValueTask> writeAction,
        CancellationToken ct
    )
    {
        using var deadline = CreateDeadline(ct);
        var targetHost = string.IsNullOrWhiteSpace(_options.LoginHost) ? _options.Host : _options.LoginHost.Trim();
        var port = _options.LoginPort;
        var endpointKey = LoginTrustStore.CanonicalEndpointKey(targetHost, port);

        return await WithValidatedConnectionAsync(
                targetHost,
                port,
                endpointKey,
                async stream =>
                {
                    var frames = new ClientLoginFrames(stream);
                    await frames
                        .WriteAsync(
                            MessageIds.LoginHello,
                            new LoginHello(Version, _contractHash, _clientVersion, LoginPurpose.AccountAction),
                            deadline.Token
                        )
                        .ConfigureAwait(false);
                    await frames
                        .WriteAsync(
                            MessageIds.AccountActionAuthenticate,
                            new AccountActionAuthenticate(username, password, clientNonce),
                            deadline.Token
                        )
                        .ConfigureAwait(false);
                    var authenticated = await frames.ReadAsync(deadline.Token).ConfigureAwait(false);
                    if (authenticated is not { } authReply)
                    {
                        throw new LoginEndpointException(
                            LoginEndpointErrorCode.Protocol,
                            "The login server closed the account action before answering."
                        );
                    }

                    if (authReply.MessageId == MessageIds.ProtocolError)
                    {
                        throw new LoginEndpointException(
                            LoginEndpointErrorCode.Protocol,
                            "The login server refused the account action."
                        );
                    }

                    if (
                        authReply.MessageId != MessageIds.AccountActionAuthenticated
                        || authReply.Payload is not AccountActionAuthenticated outcome
                    )
                    {
                        throw new LoginEndpointException(
                            LoginEndpointErrorCode.Protocol,
                            "The login server sent an unexpected answer."
                        );
                    }

                    if (outcome.ErrorCode != 0)
                    {
                        return new AccountActionResult(outcome.ErrorCode);
                    }

                    await writeAction(frames, deadline.Token).ConfigureAwait(false);
                    var action = await frames.ReadAsync(deadline.Token).ConfigureAwait(false);
                    if (
                        action is not { MessageId: MessageIds.AccountActionResult, Payload: AccountActionResult result }
                    )
                    {
                        throw new LoginEndpointException(
                            LoginEndpointErrorCode.Protocol,
                            "The login server closed the account action before answering."
                        );
                    }

                    return result;
                },
                deadline.Token
            )
            .ConfigureAwait(false);
    }

    private async Task<T> WithValidatedConnectionAsync<T>(
        string targetHost,
        int port,
        string endpointKey,
        Func<Stream, Task<T>> action,
        CancellationToken ct
    )
    {
        var mode = _options.TrustMode ?? LoginTrustMode.Pinned;
        var given = !string.IsNullOrWhiteSpace(_options.Pin);

        // A server on this computer needs no pin: whoever could answer in its place already runs here.
        if (_options.TrustMode is null && !given && UdpTransportListener.IsLoopbackHost(targetHost))
        {
            return await ConnectValidatedAsync(targetHost, port, mode: null, pin: null, action, ct)
                .ConfigureAwait(false);
        }

        var hasRecord = _store.TryGet(endpointKey, out var record);
        string? pin = null;

        // A pin the owner gave replaces the saved one: it is how a player follows a new certificate.
        var replaces =
            mode == LoginTrustMode.Pinned
            && given
            && !(hasRecord && LoginTrustStore.NormalizeEnteredPin(_options.Pin) == record.Pin);
        if (hasRecord && !replaces)
        {
            if (record.Mode != mode)
            {
                throw new LoginEndpointException(
                    LoginEndpointErrorCode.TrustStoreConflict,
                    $"The saved trust record for {endpointKey} is {record.Mode} but the connection is configured for {mode}. Reset it explicitly to change modes."
                );
            }

            pin = record.Pin;
        }
        else if (mode == LoginTrustMode.Pinned)
        {
            var observed = await ProbeCertificateAsync(targetHost, port, ct).ConfigureAwait(false);
            var entered = _options.Pin;
            if (string.IsNullOrWhiteSpace(entered) && _options.PinEntry is { } prompt)
            {
                entered = prompt(new LoginPinRequest(endpointKey, observed.Fingerprint))
                    ?? throw new LoginEndpointException(
                        LoginEndpointErrorCode.PinEntryCancelled,
                        "The server identity was not accepted. Nothing was saved."
                    )
                    {
                        Fingerprint = observed.Fingerprint,
                        Endpoint = endpointKey,
                    };
            }

            if (string.IsNullOrWhiteSpace(entered))
            {
                throw new LoginEndpointException(
                    LoginEndpointErrorCode.TrustRequired,
                    $"No trust record exists for {endpointKey}. The server presented SHA-256 fingerprint {observed.Fingerprint}. Ask the server owner for the fingerprint and start the client with --pin <fingerprint>."
                )
                {
                    Fingerprint = observed.Fingerprint,
                    Endpoint = endpointKey,
                };
            }

            var normalized = LoginTrustStore.NormalizeEnteredPin(entered);
            if (normalized is null || !LoginTrustStore.FingerprintMatches(observed.Der, normalized))
            {
                throw new LoginEndpointException(
                    LoginEndpointErrorCode.PinMismatch,
                    "The entered fingerprint does not match the certificate the server presented. Nothing was saved."
                )
                {
                    Fingerprint = observed.Fingerprint,
                    Endpoint = endpointKey,
                };
            }

            _store.Store(endpointKey, new LoginTrustRecord(LoginTrustMode.Pinned, normalized));
            pin = normalized;
        }

        // Ca mode never stores a pin; Pinned mode now has an authoritative stored pin.
        return await ConnectValidatedAsync(targetHost, port, mode, pin, action, ct).ConfigureAwait(false);
    }

    private async Task<(string Fingerprint, byte[] Der)> ProbeCertificateAsync(
        string targetHost,
        int port,
        CancellationToken ct
    )
    {
        string? observedFingerprint = null;
        byte[]? observedDer = null;
        string? failure = null;

        using var timeout = CreateDeadline(ct);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(targetHost, port, timeout.Token).ConfigureAwait(false);
            using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, certificate, _, _) =>
            {
                if (certificate is not null)
                {
                    observedDer = certificate.GetRawCertData();
                    observedFingerprint = Convert.ToHexString(SHA256.HashData(observedDer)).ToLowerInvariant();
                }

                return false;
            });
            await ssl.AuthenticateAsClientAsync(CreateClientOptions(targetHost, LoginTrustMode.Pinned), timeout.Token)
                .ConfigureAwait(false);
        }
        catch (AuthenticationException)
        {
            // The probe deliberately rejects the presented certificate before any request bytes.
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw Timeout();
        }
        catch (Exception exception) when (exception is SocketException or IOException)
        {
            throw new LoginEndpointException(
                LoginEndpointErrorCode.Network,
                "The login endpoint could not be reached.",
                exception
            );
        }

        if (observedDer is null || observedFingerprint is null)
        {
            throw new LoginEndpointException(
                LoginEndpointErrorCode.CertificateInvalid,
                failure ?? "The login server did not present a certificate."
            );
        }

        return (observedFingerprint, observedDer);
    }

    private async Task<T> ConnectValidatedAsync<T>(
        string targetHost,
        int port,
        LoginTrustMode? mode,
        string? pin,
        Func<Stream, Task<T>> action,
        CancellationToken ct
    )
    {
        using var timeout = CreateDeadline(ct);
        string? failure = null;
        byte[]? presented = null;

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(targetHost, port, timeout.Token).ConfigureAwait(false);
            using var ssl = new SslStream(
                client.GetStream(),
                leaveInnerStreamOpen: false,
                (_, certificate, chain, errors) =>
                {
                    if (certificate is null)
                    {
                        failure = "The login server did not present a certificate.";
                        return false;
                    }

                    presented = certificate.GetRawCertData();
                    if (mode is not { } trust)
                    {
                        return true;
                    }

                    X509Certificate2? owned = null;
                    var typed = certificate as X509Certificate2 ?? (owned = new X509Certificate2(certificate));
                    try
                    {
                        failure = ValidateCertificate(typed, presented, targetHost, trust, pin, errors);
                        return failure is null;
                    }
                    finally
                    {
                        owned?.Dispose();
                    }
                }
            );
            await ssl.AuthenticateAsClientAsync(
                    CreateClientOptions(targetHost, mode ?? LoginTrustMode.Pinned),
                    timeout.Token
                )
                .ConfigureAwait(false);
            if (!LoginTlsProtocol.IsAcceptable(ssl.SslProtocol))
            {
                throw new AuthenticationException("The login connection did not negotiate the required TLS protocol.");
            }

            return await action(ssl).ConfigureAwait(false);
        }
        catch (AuthenticationException exception)
        {
            var fingerprint = presented is null
                ? string.Empty
                : Convert.ToHexString(SHA256.HashData(presented)).ToLowerInvariant();
            var code =
                mode == LoginTrustMode.Pinned && failure is not null
                    ? LoginEndpointErrorCode.PinMismatch
                    : LoginEndpointErrorCode.CertificateInvalid;
            if (
                failure?.Contains("validity", StringComparison.Ordinal) == true
                || failure?.Contains("SAN", StringComparison.Ordinal) == true
                || failure?.Contains("extended key", StringComparison.Ordinal) == true
                || failure?.Contains("key usage", StringComparison.Ordinal) == true
                || failure?.Contains("key must", StringComparison.Ordinal) == true
                || failure?.Contains("not a certificate authority", StringComparison.Ordinal) == true
            )
            {
                code = LoginEndpointErrorCode.CertificateInvalid;
            }

            throw new LoginEndpointException(
                code,
                failure ?? "The login server certificate was not trusted.",
                exception
            )
            {
                Fingerprint = fingerprint,
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw Timeout();
        }
        catch (Exception exception) when (exception is SocketException or IOException)
        {
            throw new LoginEndpointException(
                LoginEndpointErrorCode.Network,
                "The login endpoint could not be reached.",
                exception
            );
        }
    }

    private string? ValidateCertificate(
        X509Certificate2 certificate,
        byte[] der,
        string targetHost,
        LoginTrustMode mode,
        string? pin,
        SslPolicyErrors errors
    )
    {
        var profileError = LoginCertificateProfile.Validate(
            certificate,
            targetHost,
            _timeProvider.GetUtcNow().UtcDateTime,
            requireNotCa: mode == LoginTrustMode.Pinned
        );
        if (profileError is not null)
        {
            return profileError;
        }

        if (mode == LoginTrustMode.Pinned)
        {
            if (pin is null || !LoginTrustStore.FingerprintMatches(der, pin))
            {
                return "The server's certificate does not match the saved fingerprint. If the server owner changed it, start the client with --pin and the new fingerprint.";
            }

            return null;
        }

        if (errors != SslPolicyErrors.None)
        {
            return "The certificate chain or hostname did not validate.";
        }

        using var chain = new X509Chain
        {
            ChainPolicy =
            {
                RevocationMode = X509RevocationMode.Online,
                RevocationFlag = X509RevocationFlag.ExcludeRoot,
                VerificationFlags = X509VerificationFlags.NoFlag,
                DisableCertificateDownloads = false,
            },
        };
        if (!chain.Build(certificate))
        {
            return "The certificate chain or online revocation check failed.";
        }

        return null;
    }

    private static SslClientAuthenticationOptions CreateClientOptions(string targetHost, LoginTrustMode mode) =>
        new()
        {
            TargetHost = targetHost,
            EnabledSslProtocols = LoginTlsProtocol.EnabledProtocols,
            CipherSuitesPolicy = LoginTlsProtocol.CipherPolicy,
            AllowTlsResume = false,
            CertificateRevocationCheckMode =
                mode == LoginTrustMode.Ca ? X509RevocationMode.Online : X509RevocationMode.NoCheck,
        };

    private CancellationTokenSource CreateDeadline(CancellationToken ct)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.LoginTimeoutSeconds)));
        return linked;
    }

    private static LoginEndpointException Timeout() =>
        new(LoginEndpointErrorCode.Timeout, "The login endpoint did not answer in time.");
}
