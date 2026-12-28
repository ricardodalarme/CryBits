using CryBits.Client.Connection;

namespace CryBits.Client.Session;

/// <summary>What a player's program needs to know to reach a game.</summary>
public sealed record ClientCompositionOptions
{
    /// <summary>The server to connect to.</summary>
    public ClientConnectionOptions Connection { get; init; } = new();
}
