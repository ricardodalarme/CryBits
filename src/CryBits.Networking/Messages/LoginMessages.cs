using CryBits.Contracts.Modules;

namespace CryBits.Networking.Messages;

/// <summary>What a TLS login connection is opened for.</summary>
public enum LoginPurpose : byte
{
    /// <summary>Authenticate an account and receive a single-use connect token.</summary>
    SignIn = 0,

    /// <summary>Authenticate and then change the password or delete the account.</summary>
    AccountAction = 1,

    /// <summary>Sign up, recover a password or delete an account with a reset token.</summary>
    Recovery = 2,
}

/// <summary>The first message on every TLS login connection.</summary>
/// <param name="Version">The protocol version the client speaks.</param>
/// <param name="ContractHash">The contract hash the client was built from.</param>
/// <param name="ClientVersion">The human-readable client build string.</param>
/// <param name="Purpose">What this connection is opened for.</param>
[Message("net.login_hello")]
public readonly partial record struct LoginHello(
    ProtocolVersion Version,
    CryBits.Core.Hashing.ContentHash ContractHash,
    string ClientVersion,
    LoginPurpose Purpose) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(ClientVersion, MessageLimits.LoginClientVersionBytes)
        ?? (Purpose is LoginPurpose.SignIn or LoginPurpose.AccountAction or LoginPurpose.Recovery
            ? null
            : "The login purpose is not defined.");
}

/// <summary>The outcome of a sign-in: a connect token and root keys on success, an error code otherwise.</summary>
/// <param name="ErrorCode">Zero on success; otherwise the stable account error code.</param>
/// <param name="AccountId">The authenticated account, or empty on error.</param>
/// <param name="ClientNonce">The client's correlation nonce, echoed verbatim.</param>
/// <param name="ConnectToken">The single-use token (147 or 151 bytes), or empty on error.</param>
/// <param name="ClientToServerRootKey">The 32-byte client-to-server root key, or empty on error.</param>
/// <param name="ServerToClientRootKey">The 32-byte server-to-client root key, or empty on error.</param>
/// <param name="GameHost">The game listener host, or empty on error.</param>
/// <param name="GamePort">The game listener port, or zero on error.</param>
[Message("net.login_result")]
public readonly partial record struct LoginResult(
    ushort ErrorCode,
    Guid AccountId,
    Guid ClientNonce,
    ReadOnlyMemory<byte> ConnectToken,
    ReadOnlyMemory<byte> ClientToServerRootKey,
    ReadOnlyMemory<byte> ServerToClientRootKey,
    string GameHost,
    ushort GamePort) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.LoginResultViolation(this);

    /// <summary>Names the error only so no token, root key, account or host never reaches a log.</summary>
    /// <returns>The redacted description.</returns>
    public override string ToString() => $"{nameof(LoginResult)}({nameof(ErrorCode)}={ErrorCode})";
}

/// <summary>Credentials for a purpose-<see cref="LoginPurpose.AccountAction"/> connection.</summary>
/// <param name="Username">The account name.</param>
/// <param name="Password">The current password.</param>
/// <param name="ClientNonce">The client's correlation nonce.</param>
[Message("net.account_action_authenticate")]
public readonly partial record struct AccountActionAuthenticate(
    string Username,
    string Password,
    Guid ClientNonce) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Username, MessageLimits.LoginUsernameBytes)
        ?? MessageLimits.Text(Password, MessageLimits.LoginPasswordBytes);

    /// <summary>Names the type only so a password never reaches a log.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(AccountActionAuthenticate);
}

/// <summary>The outcome of account-action authentication; no token or root key is returned.</summary>
/// <param name="ErrorCode">Zero on success, otherwise a stable account error code.</param>
/// <param name="AccountId">The authenticated account, or empty on error.</param>
/// <param name="ClientNonce">The client's correlation nonce, echoed verbatim.</param>
[Message("net.account_action_authenticated")]
public readonly partial record struct AccountActionAuthenticated(
    ushort ErrorCode,
    Guid AccountId,
    Guid ClientNonce) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        ErrorCode != 0 && AccountId != Guid.Empty
            ? "A failed account-action authentication must not name an account."
            : null;

    /// <summary>Names the error only.</summary>
    /// <returns>The redacted description.</returns>
    public override string ToString() =>
        $"{nameof(AccountActionAuthenticated)}({nameof(ErrorCode)}={ErrorCode})";
}
