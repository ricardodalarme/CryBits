namespace CryBits.Server.Options;

/// <summary>
/// Where the game listener binds. Traffic is UDP and not encrypted: localhost and LAN only.
/// </summary>
public sealed record ServerNetworkOptions
{
    /// <summary>The address to bind. Use <c>0.0.0.0</c> to let other computers on the LAN join.</summary>
    public string ListenHost { get; init; } = "127.0.0.1";

    /// <summary>The UDP port, or 0 to pick a free one.</summary>
    public int ListenPort { get; init; } = 7777;
}
