namespace CryBits.Networking.Messages;

/// <summary>
/// The wire number of every engine message. Append only and never reused: a peer of another build must still
/// read <c>ClientHello</c> and <c>ProtocolError</c>. A new message also needs a line in <see cref="MessageRegistry"/>.
/// </summary>
public static class MessageIds
{
    public const ushort ClientHello = 1;
    public const ushort ServerHello = 2;
    public const ushort Authenticate = 3;
    public const ushort AuthResult = 4;
    public const ushort SelectCharacter = 5;
    public const ushort ContentManifest = 6;
    public const ushort ZoneReady = 7;
    public const ushort ProtocolError = 8;
    public const ushort KeyframeRequest = 9;
    public const ushort KeyframeResponse = 10;
    public const ushort Move = 11;

    // 12 to 64 were the engine's commands and events, retired when features registered their own.

    /// <summary>Use a map event.</summary>

    /// <summary>Answer a map event.</summary>

    /// <summary>Show a visual effect.</summary>
    public const ushort Register = 100;
    public const ushort RegisterResult = 101;
    public const ushort CreateCharacter = 102;
    public const ushort DeleteCharacter = 103;
    public const ushort CharacterList = 104;
    public const ushort SnapshotAck = 105;
    public const ushort ModuleCommand = 106;
    public const ushort ModuleEvent = 107;
    public const ushort RequestPasswordReset = 108;
    public const ushort PasswordResetRequested = 109;
    public const ushort ResetPassword = 110;
    public const ushort ChangePassword = 111;
    public const ushort DeleteAccount = 112;
    public const ushort DeleteAccountWithToken = 113;
    public const ushort AccountActionResult = 114;
    public const ushort AdminCommandRequest = 115;
    public const ushort AdminCommandResult = 116;
    public const ushort LoginHello = 117;
    public const ushort LoginResult = 118;
    public const ushort AccountActionAuthenticate = 119;
    public const ushort AccountActionAuthenticated = 120;

    /// <summary>The marks of the player's map.</summary>
    public const ushort MapMarks = 121;

    /// <summary>What a character has explored of its map.</summary>
    public const ushort MapExplored = 122;
    public const ushort ServerNotice = 123;

    /// <summary>A selected staff character must confirm the login before the content manifest.</summary>
    public const ushort StaffLoginChallenge = 124;

    /// <summary>The client confirms a staff character's extra login step.</summary>
    public const ushort StaffLoginConfirm = 125;

    /// <summary>One page of the staff report list.</summary>
    public const ushort AdminReportsPage = 126;
}
