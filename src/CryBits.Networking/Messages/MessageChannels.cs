namespace CryBits.Networking.Messages;

/// <summary>The stream a message belongs on.</summary>
public enum MessageChannel : byte
{
    Control = 0,
    Commands = 1,
    Bulk = 2,
    Snapshots = 3,
}

/// <summary>The channel of each message.</summary>
public static class MessageChannels
{
    /// <summary>Looks up the channel of a message.</summary>
    public static bool TryGet(ushort messageId, out MessageChannel channel) =>
        MessageRegistry.TryGetChannel(messageId, out channel);

    /// <summary>The channel of a message, or null when the number is unknown.</summary>
    public static MessageChannel? Of(ushort messageId) => TryGet(messageId, out var channel) ? channel : null;
}
