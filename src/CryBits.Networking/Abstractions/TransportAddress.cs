namespace CryBits.Networking.Abstractions;

/// <summary>
/// An endpoint a transport can listen on or connect to.
/// </summary>
/// <remarks>
/// The pair is deliberately transport agnostic: a loopback listener matches on the exact pair, and a
/// socket transport maps <see cref="Host"/> and <see cref="Port"/> onto its own address family.
/// </remarks>
/// <param name="Host">The host name or literal address.</param>
/// <param name="Port">The port number.</param>
public readonly record struct TransportAddress(string Host, int Port)
{
    /// <inheritdoc />
    public override string ToString() => $"{Host}:{Port}";
}
