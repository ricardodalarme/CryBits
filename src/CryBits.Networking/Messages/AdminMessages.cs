using CryBits.Contracts.Modules;

namespace CryBits.Networking.Messages;

/// <summary>The administrative actions a client with an administrative role may request.</summary>
public enum AdminActionKind : byte
{
    /// <summary>Disconnect a player.</summary>
    Kick = 0,

    /// <summary>Persist a ban and disconnect matching sessions.</summary>
    Ban = 1,

    /// <summary>Remove a persistent ban.</summary>
    Unban = 2,

    /// <summary>Block a character's chat.</summary>
    Mute = 3,

    /// <summary>Allow a muted character to chat again.</summary>
    Unmute = 4,

    /// <summary>Move a character to a map tile.</summary>
    Teleport = 5,

    /// <summary>Send a server announcement to players.</summary>
    Announce = 6,

    /// <summary>Flush active character saves.</summary>
    SaveAll = 7,

    /// <summary>Reload the live content bundle.</summary>
    ReloadContent = 8,
}

/// <summary>An administrative command sent by an authenticated client.</summary>
/// <param name="Action">The action to request.</param>
/// <param name="Target">The player, account, character or address the action names, or blank.</param>
/// <param name="Text">The reason or announcement text, or blank.</param>
/// <param name="Map">The destination map for a teleport, or empty.</param>
/// <param name="X">The destination tile X for a teleport.</param>
/// <param name="Y">The destination tile Y for a teleport.</param>
[Message("net.admin_command")]
public readonly partial record struct AdminCommandRequest(
    AdminActionKind Action,
    string Target,
    string Text,
    Guid Map,
    int X,
    int Y) : IBoundedMessage
{
    string? IBoundedMessage.Violation() =>
        MessageLimits.Text(Target, 128) ?? MessageLimits.Text(Text, 256);
}

/// <summary>The outcome of one administrative command request.</summary>
/// <param name="ErrorCode">Zero on success, otherwise a stable administrative failure code number.</param>
/// <param name="Message">A human-readable summary that never contains a secret.</param>
[Message("net.admin_result")]
public readonly partial record struct AdminCommandResult(ushort ErrorCode, string Message) : IBoundedMessage
{
    string? IBoundedMessage.Violation() => MessageLimits.Text(Message, 256);
}
