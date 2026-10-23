namespace CryBits.Protocol.Schema.Model;

/// <summary>The network channel a message is routed through.</summary>
public enum ChannelKind
{
    /// <summary>Reliable control traffic (<c>control</c>). This is the default channel.</summary>
    Control = 0,

    /// <summary>Player command traffic (<c>commands</c>).</summary>
    Commands = 1,

    /// <summary>High-volume bulk traffic (<c>bulk</c>).</summary>
    Bulk = 2,

    /// <summary>World snapshot traffic (<c>snapshots</c>).</summary>
    Snapshots = 3,
}
