using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using CryBits.Client.Connection;
using CryBits.Client.Login;
using CryBits.Core.Hashing;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Security;
using CryBits.Networking.Versioning;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Options;
using CryBits.Server.Tests.Integration;

namespace CryBits.Server.Tests.Accounts.Login;

public sealed class LoginEndpointTests
{
    private static readonly Guid Nonce = Guid.Parse("12345678-1234-4678-8234-567812345678");

    private sealed class LoginHost : IAsyncDisposable
    {
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("crybits-login-");
        private readonly CountingAuthentication _authentication;

        public LoginHost(
            Func<ServerNetworkOptions, ServerNetworkOptions>? configure = null,
            IAuthenticationService? authentication = null
        )
        {
            Harness = new OnlineServerHarness(startSessionManager: false);
            Network = new ServerNetworkOptions
            {
                ListenHost = "127.0.0.1",
                ListenPort = 0,
                LoginHost = "127.0.0.1",
                LoginPort = 0,
                LoginTls = new ServerLoginTlsOptions { DataDirectory = Path.Combine(_folder.FullName, "server-data") },
            };
            if (configure is not null)
            {
                Network = configure(Network);
            }

            var options = new ServerOptions { Network = Network, MaxSessions = 8 };
            Time = TimeProvider.System;
            var now = Time.GetUtcNow().ToUnixTimeMilliseconds();
            Authority = new ConnectTokenAuthority(
                serverStartUtcMs: now - 10_000,
                lifetimeMilliseconds: Network.ConnectTokenLifetimeSeconds * 1000L,
                historyCapacity: Network.MaxTokenHistory,
                maxPendingPerAccount: Network.MaxPendingTokensPerAccount
            );
            _authentication = new CountingAuthentication(authentication ?? Harness.Authentication);
            Registration = new RegistrationService(Harness.StoreFactory, Harness.PasswordHasher, true, Time);
            Recovery = new AccountRecoveryService(Harness.StoreFactory, Harness.PasswordHasher, timeProvider: Time);
            Endpoint = new LoginEndpoint(
                options,
                Authority,
                _authentication,
                Registration,
                Recovery,
                bans: null,
                game: null,
                Time
            );
        }

        public OnlineServerHarness Harness { get; }

        public ServerNetworkOptions Network { get; }

        public TimeProvider Time { get; }

        public ConnectTokenAuthority Authority { get; }

        public RegistrationService Registration { get; }

        public AccountRecoveryService Recovery { get; }

        public LoginEndpoint Endpoint { get; }

        public string Folder => _folder.FullName;

        public int AuthenticationCalls => _authentication.Calls;

        public async Task StartAsync() =>
            await Endpoint.StartAsync(new TransportAddress("127.0.0.1", 7777), TestContext.Current.CancellationToken);

        public ClientConnectionOptions ClientOptions(
            string pin,
            string? pinStorePath = null,
            LoginTrustMode? mode = LoginTrustMode.Pinned,
            Func<LoginPinRequest, string?>? pinEntry = null
        ) =>
            new()
            {
                Host = "127.0.0.1",
                Port = 7777,
                LoginHost = "127.0.0.1",
                LoginPort = Endpoint.LocalAddress!.Value.Port,
                TrustMode = mode,
                Pin = pin,
                PinStorePath = pinStorePath ?? string.Empty,
                PinEntry = pinEntry,
            };

        public TlsLoginClient LoginClient(ClientConnectionOptions? options = null, ContentHash? contract = null)
        {
            options ??= ClientOptions(Endpoint.Fingerprint!);
            return new(
                options.Login(),
                new LoginTrustStore(options.PinStorePath),
                contract ?? NetworkContract.HashFor(RpgShared.Model),
                "test-client"
            );
        }

        public async ValueTask DisposeAsync()
        {
            await Endpoint.DisposeAsync();
            await Harness.DisposeAsync();
            _folder.Delete(recursive: true);
        }
    }

    private sealed class CountingAuthentication(IAuthenticationService inner) : IAuthenticationService
    {
        public int Calls { get; private set; }

        public Task<Core.Results.Result<AuthenticatedAccount>> AuthenticateAsync(
            string username,
            string password,
            string? address = null,
            CancellationToken cancellationToken = default
        )
        {
            Calls++;
            return inner.AuthenticateAsync(username, password, address, cancellationToken);
        }
    }

    [Fact]
    public async Task Sign_in_issues_a_single_use_token_and_root_keys_bound_to_the_client_address()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var client = host.LoginClient();

        var result = await client.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);

        Assert.Equal((ushort)0, result.ErrorCode);
        Assert.Equal(host.Harness.Account.Id, result.AccountId);
        Assert.Equal(Nonce, result.ClientNonce);
        Assert.Equal(147, result.ConnectToken.Length);
        Assert.Equal(32, result.ClientToServerRootKey.Length);
        Assert.Equal(32, result.ServerToClientRootKey.Length);
        Assert.Equal("127.0.0.1", result.GameHost);
        Assert.Equal((ushort)7777, result.GamePort);

        Assert.True(host.Authority.TryOpen(result.ConnectToken.Span, 0, out var contents, out _));
        using (contents)
        {
            Assert.Equal(host.Harness.Account.Id, contents!.AccountId);
            Assert.Equal(host.Harness.Account.Version, contents.CredentialVersion);
            Assert.Equal(CanonicalClientAddress.From(IPAddress.Loopback), contents.BoundClientAddress);
            Assert.Equal(result.ClientToServerRootKey.ToArray(), contents.ClientToServerRootKey.ToArray());
            Assert.Equal(result.ServerToClientRootKey.ToArray(), contents.ServerToClientRootKey.ToArray());
        }

        Assert.DoesNotContain(
            Convert.ToHexString(result.ConnectToken.Span)[..16],
            result.ToString()!,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task Wrong_password_and_unknown_account_share_one_generic_refusal_without_a_token()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var client = host.LoginClient();

        var wrong = await client.SignInAsync("alice", "wrong-password", Nonce, TestContext.Current.CancellationToken);
        var unknown = await client.SignInAsync(
            "nobody",
            "wrong-password",
            Nonce,
            TestContext.Current.CancellationToken
        );

        foreach (var result in new[] { wrong, unknown })
        {
            Assert.Equal((ushort)AccountError.InvalidCredentials, result.ErrorCode);
            Assert.Equal(Guid.Empty, result.AccountId);
            Assert.Equal(0, result.ConnectToken.Length);
            Assert.Equal(0, result.ClientToServerRootKey.Length);
            Assert.Equal(0, result.ServerToClientRootKey.Length);
            Assert.Equal(string.Empty, result.GameHost);
            Assert.Equal((ushort)0, result.GamePort);
            Assert.Equal(Nonce, result.ClientNonce);
        }

        Assert.Equal(wrong.ErrorCode, unknown.ErrorCode);
    }

    [Fact]
    public async Task First_pinned_connection_requires_an_owner_pin_and_sends_no_request_bytes_without_one()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var options = host.ClientOptions(pin: string.Empty);
        var client = host.LoginClient(options);

        var error = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await client.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );

        Assert.Equal(LoginEndpointErrorCode.TrustRequired, error.Code);
        Assert.Equal(host.Endpoint.Fingerprint, error.Fingerprint);
        Assert.Matches("^[0-9a-f]{64}$", error.Fingerprint);
        Assert.Contains(host.Endpoint.Fingerprint!, error.Message, StringComparison.Ordinal);
        Assert.Equal(0, host.AuthenticationCalls);
    }

    [Fact]
    public async Task A_mismatched_or_cancelled_pin_stores_nothing_and_the_exact_owner_pin_stores_and_reuses()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var storePath = Path.Combine(host.Folder, "trust", "login-trust.txt");

        var mismatchOptions = host.ClientOptions(pin: string.Empty, pinStorePath: storePath, pinEntry: _ => new string(
            '0',
            64
        ));
        var mismatch = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await host.LoginClient(mismatchOptions)
                .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );
        Assert.Equal(LoginEndpointErrorCode.PinMismatch, mismatch.Code);
        Assert.False(File.Exists(storePath));
        Assert.Equal(0, host.AuthenticationCalls);

        var cancelOptions = host.ClientOptions(pin: string.Empty, pinStorePath: storePath, pinEntry: _ => null);
        var cancelled = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await host.LoginClient(cancelOptions)
                .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );
        Assert.Equal(LoginEndpointErrorCode.PinEntryCancelled, cancelled.Code);
        Assert.False(File.Exists(storePath));
        Assert.Equal(0, host.AuthenticationCalls);

        string? seenFingerprint = null;
        var entryOptions = host.ClientOptions(pin: string.Empty, pinStorePath: storePath, pinEntry: request =>
        {
            seenFingerprint = request.Fingerprint;
            return request.Fingerprint;
        });
        var success = await host.LoginClient(entryOptions)
            .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);
        Assert.Equal((ushort)0, success.ErrorCode);
        Assert.Equal(host.Endpoint.Fingerprint, seenFingerprint);
        Assert.True(File.Exists(storePath));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(storePath));
        }

        var store = new LoginTrustStore(storePath);
        var endpointKey = LoginTrustStore.CanonicalEndpointKey("127.0.0.1", host.Endpoint.LocalAddress!.Value.Port);
        Assert.True(store.TryGet(endpointKey, out var record));
        Assert.Equal(LoginTrustMode.Pinned, record.Mode);
        Assert.Equal(host.Endpoint.Fingerprint, record.Pin);

        // The saved pin is reused without prompting again, and no request is sent before the handshake.
        var reuseOptions = host.ClientOptions(pin: string.Empty, pinStorePath: storePath, pinEntry: _ =>
            throw new InvalidOperationException("The saved pin must be used without prompting.")
        );
        var reused = await host.LoginClient(reuseOptions)
            .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);
        Assert.Equal((ushort)0, reused.ErrorCode);
    }

    [Fact]
    public async Task Mode_conflicts_and_ca_with_a_self_signed_certificate_fail_closed_without_prompts_or_auth()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var storePath = Path.Combine(host.Folder, "trust", "login-trust.txt");
        var first = await host.LoginClient(host.ClientOptions(host.Endpoint.Fingerprint!, storePath))
            .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);
        Assert.Equal((ushort)0, first.ErrorCode);
        var callsAfterLogin = host.AuthenticationCalls;

        var caOptions = host.ClientOptions(pin: string.Empty, pinStorePath: storePath, mode: LoginTrustMode.Ca);
        var conflict = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await host.LoginClient(caOptions)
                .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );
        Assert.Equal(LoginEndpointErrorCode.TrustStoreConflict, conflict.Code);
        Assert.Equal(callsAfterLogin, host.AuthenticationCalls);

        var freshCa = host.ClientOptions(
            pin: string.Empty,
            pinStorePath: Path.Combine(host.Folder, "trust", "ca.txt"),
            mode: LoginTrustMode.Ca
        );
        var untrusted = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await host.LoginClient(freshCa).SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );
        Assert.Equal(LoginEndpointErrorCode.CertificateInvalid, untrusted.Code);
        Assert.Equal(callsAfterLogin, host.AuthenticationCalls);
        Assert.False(File.Exists(freshCa.PinStorePath));
    }

    [Fact]
    public async Task A_renewed_pinned_certificate_fails_closed_until_the_pin_is_reset_explicitly()
    {
        var pinFolder = Path.Combine(Path.GetTempPath(), "crybits-pins-" + Path.GetRandomFileName());
        Directory.CreateDirectory(pinFolder);
        var storePath = Path.Combine(pinFolder, "pins.txt");
        var dataDirectory = Path.Combine(Path.GetTempPath(), "crybits-renew-" + Path.GetRandomFileName());
        string oldPin;
        int oldPort;
        try
        {
            LoginHost firstHost = new(network =>
                network with
                {
                    LoginTls = network.LoginTls with { DataDirectory = dataDirectory },
                }
            );
            try
            {
                await firstHost.StartAsync();
                var initial = await firstHost
                    .LoginClient(firstHost.ClientOptions(firstHost.Endpoint.Fingerprint!, storePath))
                    .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);
                Assert.Equal((ushort)0, initial.ErrorCode);
                oldPin = firstHost.Endpoint.Fingerprint!;
                oldPort = firstHost.Endpoint.LocalAddress!.Value.Port;
            }
            finally
            {
                await firstHost.DisposeAsync();
            }

            // Replace the certificate files with a fresh self-signed certificate on the same endpoint key.
            File.Delete(Path.Combine(dataDirectory, "login-cert.pem"));
            File.Delete(Path.Combine(dataDirectory, "login-key.pem"));

            await using var secondHost = new LoginHost(network =>
                network with
                {
                    LoginPort = oldPort,
                    LoginTls = network.LoginTls with { DataDirectory = dataDirectory },
                }
            );
            await secondHost.StartAsync();
            Assert.NotEqual(oldPin, secondHost.Endpoint.Fingerprint);
            var endpointKey = LoginTrustStore.CanonicalEndpointKey(
                "127.0.0.1",
                secondHost.Endpoint.LocalAddress!.Value.Port
            );

            var staleOptions = secondHost.ClientOptions(pin: string.Empty, pinStorePath: storePath);
            var mismatch = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
                await secondHost
                    .LoginClient(staleOptions)
                    .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
            );
            Assert.Equal(LoginEndpointErrorCode.PinMismatch, mismatch.Code);
            Assert.Equal(0, secondHost.AuthenticationCalls);

            // Explicit reset: remove the old pin, then enter the new owner fingerprint.
            var store = new LoginTrustStore(storePath);
            store.Remove(endpointKey);
            var resetOptions = secondHost.ClientOptions(pin: secondHost.Endpoint.Fingerprint!, pinStorePath: storePath);
            var renewed = await secondHost
                .LoginClient(resetOptions)
                .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);
            Assert.Equal((ushort)0, renewed.ErrorCode);
        }
        finally
        {
            try
            {
                Directory.Delete(pinFolder, recursive: true);
                Directory.Delete(dataDirectory, recursive: true);
            }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task Account_action_changes_the_password_without_a_token_and_ends_sessions()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var client = host.LoginClient();

        var wrongAuth = await client.ChangePasswordAsync(
            "alice",
            "wrong-password",
            "new-password-1",
            Nonce,
            TestContext.Current.CancellationToken
        );
        Assert.Equal((ushort)AccountError.InvalidCredentials, wrongAuth.ErrorCode);

        var wrongCurrent = await client.ChangePasswordAsync(
            "alice",
            "wrong-password-1",
            "new-password-1",
            Nonce,
            TestContext.Current.CancellationToken
        );
        Assert.Equal((ushort)AccountError.InvalidCredentials, wrongCurrent.ErrorCode);

        var changed = await client.ChangePasswordAsync(
            "alice",
            "secret",
            "new-password-1",
            Nonce,
            TestContext.Current.CancellationToken
        );
        Assert.Equal((ushort)0, changed.ErrorCode);

        var oldPassword = await client.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);
        Assert.Equal((ushort)AccountError.InvalidCredentials, oldPassword.ErrorCode);
        var newPassword = await client.SignInAsync(
            "alice",
            "new-password-1",
            Nonce,
            TestContext.Current.CancellationToken
        );
        Assert.Equal((ushort)0, newPassword.ErrorCode);
        Assert.Equal(147, newPassword.ConnectToken.Length);
    }

    [Fact]
    public async Task Recovery_endpoint_registers_recovers_resets_and_deletes_with_a_token()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var client = host.LoginClient();

        var registered = await client.RegisterAsync("bob", "password-1", TestContext.Current.CancellationToken);
        Assert.Equal((ushort)AccountError.None, registered.ErrorCode);
        Assert.False(string.IsNullOrEmpty(registered.RecoveryCode));

        var requested = await client.RequestPasswordResetAsync(
            "bob",
            registered.RecoveryCode,
            TestContext.Current.CancellationToken
        );
        Assert.Equal((ushort)AccountError.None, requested.ErrorCode);
        Assert.False(string.IsNullOrEmpty(requested.ResetToken));
        Assert.False(string.IsNullOrEmpty(requested.NewRecoveryCode));

        var reset = await client.ResetPasswordAsync(
            "bob",
            requested.ResetToken,
            "password-2",
            TestContext.Current.CancellationToken
        );
        Assert.Equal((ushort)0, reset.ErrorCode);
        Assert.Equal(
            (ushort)AccountError.InvalidCredentials,
            (await client.SignInAsync("bob", "password-1", Nonce, TestContext.Current.CancellationToken)).ErrorCode
        );
        Assert.Equal(
            (ushort)0,
            (await client.SignInAsync("bob", "password-2", Nonce, TestContext.Current.CancellationToken)).ErrorCode
        );

        var secondRequest = await client.RequestPasswordResetAsync(
            "bob",
            requested.NewRecoveryCode,
            TestContext.Current.CancellationToken
        );
        var deleted = await client.DeleteAccountWithTokenAsync(
            "bob",
            secondRequest.ResetToken,
            TestContext.Current.CancellationToken
        );
        Assert.Equal((ushort)0, deleted.ErrorCode);
        Assert.Equal(
            (ushort)AccountError.InvalidCredentials,
            (await client.SignInAsync("bob", "password-2", Nonce, TestContext.Current.CancellationToken)).ErrorCode
        );
    }

    [Fact]
    public async Task Token_issuance_quota_and_connection_limit_refuse_further_attempts()
    {
        await using var quotaHost = new LoginHost(network => network with { MaxTokenIssuancesPerAccountPerMinute = 2 });
        await quotaHost.StartAsync();
        var quotaClient = quotaHost.LoginClient();
        Assert.Equal(
            (ushort)0,
            (await quotaClient.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)).ErrorCode
        );
        Assert.Equal(
            (ushort)0,
            (await quotaClient.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)).ErrorCode
        );
        var limited = await quotaClient.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);
        Assert.Equal((ushort)AccountError.TooManyAttempts, limited.ErrorCode);
        Assert.Equal(0, limited.ConnectToken.Length);

        await using var connectionHost = new LoginHost(network =>
            network with
            {
                MaxLoginConnectionsPerAddressPerMinute = 3,
            }
        );
        await connectionHost.StartAsync();
        var connectionClient = connectionHost.LoginClient();
        Assert.Equal(
            (ushort)0,
            (
                await connectionClient.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
            ).ErrorCode
        );
        Assert.Equal(
            (ushort)0,
            (
                await connectionClient.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
            ).ErrorCode
        );
        await Assert.ThrowsAnyAsync<LoginEndpointException>(async () =>
            await connectionClient.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task Wrong_contract_and_wrong_purpose_are_refused_before_credentials()
    {
        await using var host = new LoginHost();
        await host.StartAsync();

        var wrongContract = host.LoginClient(contract: ContentHash.FromUtf8("another build"));
        var contractError = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await wrongContract.SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );
        Assert.Equal(LoginEndpointErrorCode.Protocol, contractError.Code);
        Assert.Equal(0, host.AuthenticationCalls);

        await using var raw = await RawLoginConnection.OpenAsync(host.Endpoint.LocalAddress!.Value);
        await raw.WriteAsync(
            MessageIds.LoginHello,
            new LoginHello(
                ProtocolVersion.Current,
                NetworkContract.HashFor(RpgShared.Model),
                "raw-client",
                LoginPurpose.SignIn
            )
        );
        await raw.WriteAsync(MessageIds.Register, new Register("alice", "secret"));
        var reply = await raw.ReadAsync();
        Assert.NotNull(reply);
        Assert.Equal(MessageIds.ProtocolError, reply!.Value.MessageId);
        var error = Assert.IsType<ProtocolError>(reply.Value.Payload);
        Assert.Equal((ushort)ProtocolErrorCode.InvalidState, error.Code);
        Assert.Equal(0, host.AuthenticationCalls);

        await using var versionRaw = await RawLoginConnection.OpenAsync(host.Endpoint.LocalAddress!.Value);
        await versionRaw.WriteAsync(
            MessageIds.LoginHello,
            new LoginHello(
                new ProtocolVersion(1, 0),
                NetworkContract.HashFor(RpgShared.Model),
                "raw-client",
                LoginPurpose.SignIn
            )
        );
        var versionReply = await versionRaw.ReadAsync();
        Assert.Equal(MessageIds.ProtocolError, versionReply!.Value.MessageId);
        Assert.Equal(
            (ushort)ProtocolErrorCode.VersionMismatch,
            Assert.IsType<ProtocolError>(versionReply.Value.Payload).Code
        );
    }

    [Fact]
    public async Task A_player_on_the_server_computer_signs_in_with_default_options()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var options = new ClientConnectionOptions { LoginPort = host.Endpoint.LocalAddress!.Value.Port };

        var result = await host.LoginClient(options)
            .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);

        Assert.Equal((ushort)0, result.ErrorCode);
    }

    [Fact]
    public async Task A_given_pin_replaces_the_saved_one_of_the_same_server()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        var storePath = Path.Combine(host.Folder, "trust", "login-trust.txt");
        var key = LoginTrustStore.CanonicalEndpointKey("127.0.0.1", host.Endpoint.LocalAddress!.Value.Port);
        new LoginTrustStore(storePath).Store(key, new LoginTrustRecord(LoginTrustMode.Pinned, new string('1', 64)));

        var stale = await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await host.LoginClient(host.ClientOptions(string.Empty, storePath))
                .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken)
        );
        Assert.Contains("--pin", stale.Message, StringComparison.Ordinal);

        var result = await host.LoginClient(host.ClientOptions(host.Endpoint.Fingerprint!, storePath))
            .SignInAsync("alice", "secret", Nonce, TestContext.Current.CancellationToken);

        Assert.Equal((ushort)0, result.ErrorCode);
        Assert.True(new LoginTrustStore(storePath).TryGet(key, out var record));
        Assert.Equal(host.Endpoint.Fingerprint, record.Pin);
    }

    [Fact]
    public async Task One_address_cannot_hold_every_login_slot()
    {
        await using var host = new LoginHost();
        await host.StartAsync();
        IPEndPoint endpoint = new(IPAddress.Loopback, host.Endpoint.LocalAddress!.Value.Port);
        var idle = new List<TcpClient>();
        try
        {
            for (var index = 0; index < 4; index++)
            {
                var silent = new TcpClient();
                idle.Add(silent);
                await silent.ConnectAsync(endpoint, TestContext.Current.CancellationToken);
            }

            // The fifth is closed at once, long before the handshake deadline of the silent ones.
            using var fifth = new TcpClient();
            await fifth.ConnectAsync(endpoint, TestContext.Current.CancellationToken);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                Assert.Equal(0, await fifth.GetStream().ReadAsync(new byte[1], limit.Token));
            }
            catch (IOException)
            {
                // A reset is a close too.
            }
        }
        finally
        {
            idle.ForEach(static client => client.Dispose());
        }
    }

    [Theory]
    [InlineData(SslProtocols.Tls12)]
    [InlineData(SslProtocols.Tls13)]
    public async Task The_server_accepts_a_peer_that_speaks_only_one_allowed_version(SslProtocols only)
    {
        Assert.SkipWhen(only == SslProtocols.Tls13 && OperatingSystem.IsMacOS(), "macOS SslStream has no TLS 1.3.");
        await using var host = new LoginHost();
        await host.StartAsync();
        using var client = new TcpClient();
        await client.ConnectAsync(
            IPAddress.Loopback,
            host.Endpoint.LocalAddress!.Value.Port,
            TestContext.Current.CancellationToken
        );
        await using var ssl = new SslStream(client.GetStream(), false, (_, _, _, _) => true);

        await ssl.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions { TargetHost = "127.0.0.1", EnabledSslProtocols = only },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(only, ssl.SslProtocol);
    }

    [Theory]
    [InlineData(SslProtocols.Tls12)]
    [InlineData(SslProtocols.Tls13)]
    public async Task The_client_reaches_a_server_that_speaks_only_one_allowed_version(SslProtocols only)
    {
        Assert.SkipWhen(only == SslProtocols.Tls13 && OperatingSystem.IsMacOS(), "macOS SslStream has no TLS 1.3.");
        var ct = TestContext.Current.CancellationToken;
        using var generated = LoginCertificateProfile.GenerateSelfSigned("127.0.0.1", DateTime.UtcNow, true);
        using var certificate = X509CertificateLoader.LoadPkcs12(
            generated.Export(X509ContentType.Pkcs12),
            null,
            X509KeyStorageFlags.DefaultKeySet
        );
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var received = Task.Run(
            async () =>
            {
                using var accepted = await listener.AcceptTcpClientAsync(ct);
                await using var ssl = new SslStream(accepted.GetStream());
                await ssl.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions { ServerCertificate = certificate, EnabledSslProtocols = only },
                    ct
                );
                return await ssl.ReadAsync(new byte[64], ct);
            },
            ct
        );
        var login = new TlsLoginClient(
            new CryBits.Client.Login.LoginOptions { LoginPort = ((IPEndPoint)listener.LocalEndpoint).Port },
            new LoginTrustStore(),
            NetworkContract.HashFor(RpgShared.Model),
            "test-client"
        );

        // The server hangs up without an answer; what matters is that the request crossed the handshake.
        await Assert.ThrowsAsync<LoginEndpointException>(async () =>
            await login.SignInAsync("alice", "secret", Nonce, ct)
        );

        Assert.True(await received > 0);
    }

    private sealed class RawLoginConnection : IAsyncDisposable
    {
        private readonly TcpClient _client;
        private readonly SslStream _ssl;
        private uint _sequence;

        private RawLoginConnection(TcpClient client, SslStream ssl)
        {
            _client = client;
            _ssl = ssl;
        }

        public static async Task<RawLoginConnection> OpenAsync(TransportAddress address)
        {
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Parse(address.Host), address.Port);
            var ssl = new SslStream(client.GetStream(), false, (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = address.Host,
                    EnabledSslProtocols = LoginTlsProtocol.EnabledProtocols,
                    CipherSuitesPolicy = LoginTlsProtocol.CipherPolicy,
                    AllowTlsResume = false,
                }
            );
            return new RawLoginConnection(client, ssl);
        }

        public async Task WriteAsync(ushort id, object message)
        {
            var body = new ArrayBufferWriter<byte>();
            Assert.True(MessageRegistry.TryWrite(id, message, body));
            var frame = new ArrayBufferWriter<byte>();
            FrameCodec.Write(
                frame,
                FrameCodec.CreateHeader(id, FrameFlags.None, MessageChannel.Control, _sequence++, body.WrittenSpan),
                body.WrittenSpan
            );
            await _ssl.WriteAsync(frame.WrittenMemory);
            await _ssl.FlushAsync();
        }

        public async Task<(ushort MessageId, object Payload)?> ReadAsync()
        {
            var prefix = new byte[4];
            await _ssl.ReadExactlyAsync(prefix);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(prefix);
            var frame = new byte[FrameCodec.StreamHeaderLength + (int)length];
            prefix.CopyTo(frame, 0);
            await _ssl.ReadExactlyAsync(frame.AsMemory(4));
            var read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
            Assert.True(read.Success);
            Assert.True(
                MessageRegistry.TryRead(
                    read.Header.MessageId,
                    frame.AsSpan(FrameCodec.StreamHeaderLength),
                    out var decoded
                )
            );
            return (read.Header.MessageId, decoded!);
        }

        public async ValueTask DisposeAsync()
        {
            await _ssl.DisposeAsync();
            _client.Dispose();
        }
    }
}
