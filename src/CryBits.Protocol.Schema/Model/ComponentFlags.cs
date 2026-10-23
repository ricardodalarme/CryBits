using System;

namespace CryBits.Protocol.Schema.Model;

/// <summary>Storage and replication traits declared on a component.</summary>
[Flags]
public enum ComponentFlags
{
    /// <summary>No flags.</summary>
    None = 0,

    /// <summary>The component is replicated to clients (<c>replicated</c>).</summary>
    Replicated = 1,

    /// <summary>
    /// The component exists only on the server (<c>server_only</c>). This flag
    /// implies the component is not replicated, so it cannot be combined with
    /// <see cref="Replicated"/>.
    /// </summary>
    ServerOnly = 2,

    /// <summary>The component is persisted across sessions (<c>persistent</c>).</summary>
    Persistent = 4,
}
