using System.Collections.Immutable;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;

namespace CryBits.Networking.Messages;

/// <summary>The wire version a program speaks.</summary>
public readonly record struct ProtocolVersion(ushort Major, ushort Minor);

/// <summary>One character on the selection screen.</summary>
public readonly record struct CharacterSummary(Guid CharacterId, string Name, Guid ClassId, ushort Level);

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
    InviteCodeRequired = 16,
    InviteCodeInvalid = 17,
    InvalidRecoveryCode = 18,
    InvalidResetToken = 19,
    ResetTokenExpired = 20,
    InvalidCurrentPassword = 21,
    EmailRecoveryUnavailable = 22,
    AccountNotFound = 23,
}

/// <summary>First client message. <c>Contract</c> is filled by development builds so a mismatch can be named.</summary>
[Message("net.client_hello")]
public readonly partial record struct ClientHello(ProtocolVersion Version, ContentHash ContractHash, string ClientVersion, Guid ContentRevision, ulong Capabilities, ImmutableArray<string> Contract = default);

/// <summary>Session identity, rates and live content.</summary>
[Message("net.server_hello")]
public readonly partial record struct ServerHello(Guid SessionToken, ushort TickRate, ushort SnapshotRate, ContentHash ContentManifestHash, ulong ServerTick, ulong Capabilities);

/// <summary>Credentials. Never log them.</summary>
[Message("net.authenticate")]
public readonly partial record struct Authenticate(string Username, string Password, Guid ClientNonce)
{
    /// <summary>Names the type only, so a password never reaches a log.</summary>
    public override string ToString() => nameof(Authenticate);
}

/// <summary>Authentication outcome and the eight character slots.</summary>
[Message("net.auth_result")]
public readonly partial record struct AuthResult(Guid AccountId, ImmutableArray<CharacterSummary> Characters, ushort ErrorCode) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Characters(Characters);
}

/// <summary>The character the player chose.</summary>
[Message("net.select_character")]
public readonly partial record struct SelectCharacter(Guid CharacterId);

/// <summary>The live content the client must load.</summary>
[Message("net.content_manifest")]
public readonly partial record struct ContentManifest(Guid ContentRevision, uint AssetCount, ContentHash ManifestHash, Guid ZoneId);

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
public readonly partial record struct KeyframeResponse(Guid ZoneId, uint SnapshotSequence, ReadOnlyMemory<byte> Payload);

/// <summary>Creates an account. The invite code is only needed on an invite-only server.</summary>
[Message("net.register")]
public readonly partial record struct Register(string Username, string Password, string InviteCode = "")
{
    /// <summary>Names the type only, so a password never reaches a log.</summary>
    public override string ToString() => nameof(Register);
}

/// <summary>Outcome of Register. The recovery code is returned only on success.</summary>
[Message("net.register_result")]
public readonly partial record struct RegisterResult(ushort ErrorCode, string RecoveryCode = "")
{
    /// <summary>Names the error only, so a recovery code never reaches a log.</summary>
    public override string ToString() => $"{nameof(RegisterResult)}({nameof(ErrorCode)}={ErrorCode})";
}

/// <summary>Creates a character. An empty class takes the game's first.</summary>
[Message("net.create_character")]
public readonly partial record struct CreateCharacter(string Name, Guid ClassId);

/// <summary>Deletes a character.</summary>
[Message("net.delete_character")]
public readonly partial record struct DeleteCharacter(Guid CharacterId);

/// <summary>The account's characters after a change.</summary>
[Message("net.character_list")]
public readonly partial record struct CharacterList(ushort ErrorCode, ImmutableArray<CharacterSummary> Characters) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Characters(Characters);
}

/// <summary>The newest snapshot the client applied.</summary>
[Message("net.snapshot_ack")]
public readonly partial record struct SnapshotAck(Guid ZoneId, uint SnapshotSequence);
