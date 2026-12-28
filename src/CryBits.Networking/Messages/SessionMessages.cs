using System.Collections.Immutable;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;

namespace CryBits.Networking.Messages;

/// <summary>The wire version a program speaks.</summary>
public readonly record struct ProtocolVersion(ushort Major, ushort Minor)
{
    /// <summary>The version this build speaks. Raise the major number when the wire layout changes.</summary>
    public static ProtocolVersion Current { get; } = new(5, 0);
}

/// <summary>One character on the selection screen, with what it looks like in the world.</summary>
/// <param name="CharacterId">The character identity, or empty for a free slot.</param>
/// <param name="Name">The display name.</param>
/// <param name="ClassId">The class definition.</param>
/// <param name="Level">The level.</param>
/// <param name="LookId">The chosen look, or empty for the class sprite.</param>
/// <param name="Equipment">The worn items that change the look, indexed by equipment slot; trailing empty slots are left out.</param>
public readonly record struct CharacterSummary(
    Guid CharacterId,
    string Name,
    Guid ClassId,
    ushort Level,
    Guid LookId = default,
    ImmutableArray<Guid> Equipment = default
);

/// <summary>Optional features a peer advertises.</summary>
[Flags]
public enum ProtocolCapabilities : byte
{
    None = 0,
    Snapshots = 1,
    Compression = 2,
    ContentDelta = 4,
    TickAcknowledgement = 8,
}

/// <summary>Why an account or character request was refused. Zero is success.</summary>
public enum AccountError : byte
{
    None = 0,
    InvalidName = 1,
    NameTaken = 2,
    InvalidPassword = 3,
    RegistrationClosed = 4,
    TooManyAttempts = 5,
    TooManyCharacters = 6,
    UnknownClass = 7,
    CharacterNotFound = 8,
    Internal = 9,
    CharacterInUse = 10,
    NameTooShort = 11,
    NameTooLong = 12,
    NameHasInvalidCharacters = 13,
    NameReserved = 14,
    NameLooksLikeAnother = 15,
    InvalidRecoveryCode = 18,
    InvalidResetToken = 19,
    ResetTokenExpired = 20,
    InvalidCurrentPassword = 21,
    AccountNotFound = 23,
    UnknownLook = 24,

    /// <summary>The username or password is incorrect, or the account cannot sign in.</summary>
    InvalidCredentials = 26,
}

/// <summary>First client message. <c>Contract</c> is filled by development builds so a mismatch can be named.</summary>
[Message("net.client_hello")]
public readonly partial record struct ClientHello(
    ProtocolVersion Version,
    ContentHash ContractHash,
    string ClientVersion,
    Guid ContentRevision,
    ulong Capabilities,
    ImmutableArray<string> Contract = default
);

/// <summary>Session identity, rates and live content.</summary>
[Message("net.server_hello")]
public readonly partial record struct ServerHello(
    Guid SessionToken,
    ushort TickRate,
    ushort SnapshotRate,
    ContentHash ContentManifestHash,
    ulong ServerTick,
    ulong Capabilities,
    ulong ClockOffset = 0
);

/// <summary>Credentials. Never log them.</summary>
[Message("net.authenticate")]
public readonly partial record struct Authenticate(string Username, string Password, Guid ClientNonce) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Username, MessageLimits.LoginUsernameBytes)
        ?? MessageLimits.Text(Password, MessageLimits.LoginPasswordBytes);

    /// <summary>Names the type only, so a password never reaches a log.</summary>
    public override string ToString() => nameof(Authenticate);
}

/// <summary>Authentication outcome and the eight character slots.</summary>
[Message("net.auth_result")]
public readonly partial record struct AuthResult(
    Guid AccountId,
    ImmutableArray<CharacterSummary> Characters,
    ushort ErrorCode
) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Characters(Characters);
}

/// <summary>The character the player chose.</summary>
[Message("net.select_character")]
public readonly partial record struct SelectCharacter(Guid CharacterId);

/// <summary>The live content the client must load.</summary>
[Message("net.content_manifest")]
public readonly partial record struct ContentManifest(
    Guid ContentRevision,
    uint AssetCount,
    ContentHash ManifestHash,
    Guid ZoneId
);

/// <summary>The client loaded the zone.</summary>
[Message("net.zone_ready")]
public readonly partial record struct ZoneReady(Guid ZoneId, Guid ContentRevision);

/// <summary>A structured rejection. Never carries credentials.</summary>
[Message("net.protocol_error")]
public readonly partial record struct ProtocolError(ushort Code, string Detail);

/// <summary>The client needs a full snapshot.</summary>
[Message("net.keyframe_request")]
public readonly partial record struct KeyframeRequest(Guid ZoneId, uint LastSnapshotSequence);

/// <summary>A full snapshot.</summary>
[Message("net.keyframe_response")]
public readonly partial record struct KeyframeResponse(
    Guid ZoneId,
    uint SnapshotSequence,
    ReadOnlyMemory<byte> Payload
);

/// <summary>Creates an account.</summary>
[Message("net.register")]
public readonly partial record struct Register(string Username, string Password) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Username, MessageLimits.LoginUsernameBytes)
        ?? MessageLimits.Text(Password, MessageLimits.LoginPasswordBytes);

    /// <summary>Names the type only, so a password never reaches a log.</summary>
    public override string ToString() => nameof(Register);
}

/// <summary>Outcome of Register. The recovery code is returned only on success.</summary>
[Message("net.register_result")]
public readonly partial record struct RegisterResult(ushort ErrorCode, string RecoveryCode = "") : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(RecoveryCode, MessageLimits.RecoveryCodeBytes);

    /// <summary>Names the error only, so a recovery code never reaches a log.</summary>
    public override string ToString() => $"{nameof(RegisterResult)}({nameof(ErrorCode)}={ErrorCode})";
}

/// <summary>Creates a character. An empty class takes the game's first; an empty look takes the class's first offered look.</summary>
[Message("net.create_character")]
public readonly partial record struct CreateCharacter(string Name, Guid ClassId, Guid LookId = default);

/// <summary>Deletes a character.</summary>
[Message("net.delete_character")]
public readonly partial record struct DeleteCharacter(Guid CharacterId);

/// <summary>The account's characters after a change.</summary>
[Message("net.character_list")]
public readonly partial record struct CharacterList(ushort ErrorCode, ImmutableArray<CharacterSummary> Characters)
    : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Characters(Characters);
}

/// <summary>The newest snapshot the client applied.</summary>
[Message("net.snapshot_ack")]
public readonly partial record struct SnapshotAck(Guid ZoneId, uint SnapshotSequence);

/// <summary>Requests a password reset token with a recovery code.</summary>
[Message("net.request_password_reset")]
public readonly partial record struct RequestPasswordReset(string Username, string RecoveryCode) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Username, MessageLimits.LoginUsernameBytes)
        ?? MessageLimits.Text(RecoveryCode, MessageLimits.RecoveryCodeBytes);

    /// <summary>Names the type only, so a recovery code never reaches a log.</summary>
    public override string ToString() => nameof(RequestPasswordReset);
}

/// <summary>
/// Outcome of a password reset request: the reset token and the new recovery code, both empty on error.
/// The new code is returned once, because the old one was consumed.
/// </summary>
[Message("net.password_reset_requested")]
public readonly partial record struct PasswordResetRequested(
    ushort ErrorCode,
    string ResetToken = "",
    string NewRecoveryCode = ""
) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(ResetToken, MessageLimits.ResetTokenBytes)
        ?? MessageLimits.Text(NewRecoveryCode, MessageLimits.RecoveryCodeBytes);

    /// <summary>Names the error only, so no token or code reaches a log.</summary>
    public override string ToString() => $"{nameof(PasswordResetRequested)}({nameof(ErrorCode)}={ErrorCode})";
}

/// <summary>Sets a new password using a single-use reset token.</summary>
[Message("net.reset_password")]
public readonly partial record struct ResetPassword(string Username, string ResetToken, string NewPassword)
    : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Username, MessageLimits.LoginUsernameBytes)
        ?? MessageLimits.Text(ResetToken, MessageLimits.ResetTokenBytes)
        ?? MessageLimits.Text(NewPassword, MessageLimits.LoginPasswordBytes);

    /// <summary>Names the type only, so no token or password reaches a log.</summary>
    public override string ToString() => nameof(ResetPassword);
}

/// <summary>Changes the password of an authenticated account.</summary>
[Message("net.change_password")]
public readonly partial record struct ChangePassword(string CurrentPassword, string NewPassword) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(CurrentPassword, MessageLimits.LoginPasswordBytes)
        ?? MessageLimits.Text(NewPassword, MessageLimits.LoginPasswordBytes);

    /// <summary>Names the type only, so no password reaches a log.</summary>
    public override string ToString() => nameof(ChangePassword);
}

/// <summary>Deletes the authenticated account and its data.</summary>
[Message("net.delete_account")]
public readonly partial record struct DeleteAccount(string Password) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(Password, MessageLimits.LoginPasswordBytes);

    /// <summary>Names the type only, so no password reaches a log.</summary>
    public override string ToString() => nameof(DeleteAccount);
}

/// <summary>Deletes an account and its data using a single-use reset token.</summary>
[Message("net.delete_account_with_token")]
public readonly partial record struct DeleteAccountWithToken(string Username, string ResetToken) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Username, MessageLimits.LoginUsernameBytes)
        ?? MessageLimits.Text(ResetToken, MessageLimits.ResetTokenBytes);

    /// <summary>Names the type only, so no token reaches a log.</summary>
    public override string ToString() => nameof(DeleteAccountWithToken);
}

/// <summary>Outcome of a password change, password reset or account deletion.</summary>
[Message("net.account_action_result")]
public readonly partial record struct AccountActionResult(ushort ErrorCode) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => null;

    /// <summary>Names the error only.</summary>
    public override string ToString() => $"{nameof(AccountActionResult)}({nameof(ErrorCode)}={ErrorCode})";
}

/// <summary>A line the server wrote itself: an admin's notice or a restart warning.</summary>
[Message("crybits.server_notice")]
public readonly partial record struct ServerNotice(string Message) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(Message, 256);
}

/// <summary>The selected character holds a staff role that requires a second login confirmation.</summary>
/// <param name="RoleName">The localized name of the staff role the player is entering as.</param>
[Message("net.staff_login_challenge")]
public readonly partial record struct StaffLoginChallenge(string RoleName) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(RoleName, 64);
}

/// <summary>The player confirmed the extra login step of a staff character.</summary>
/// <param name="CharacterId">The selected character identity.</param>
[Message("net.staff_login_confirm")]
public readonly partial record struct StaffLoginConfirm(Guid CharacterId);
