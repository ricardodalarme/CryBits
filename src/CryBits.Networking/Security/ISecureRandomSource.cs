using System.Security.Cryptography;

namespace CryBits.Networking.Security;

/// <summary>
/// The only randomness seam for keys, salts, nonces and token identifiers.
/// </summary>
/// <remarks>
/// Production uses the operating system generator. Tests inject a fixed stream to produce golden bytes
/// and deterministic handshakes; no code in this project reaches for an unseeded random source or a
/// platform-generated identifier.
/// </remarks>
public interface ISecureRandomSource
{
    /// <summary>Fills <paramref name="destination"/> with cryptographically strong random bytes.</summary>
    /// <param name="destination">The buffer to fill.</param>
    void Fill(Span<byte> destination);
}

/// <summary>Fills buffers from the operating system cryptographic generator.</summary>
public sealed class SystemSecureRandomSource : ISecureRandomSource
{
    /// <summary>The shared production source. It holds no mutable state.</summary>
    public static SystemSecureRandomSource Instance { get; } = new();

    /// <inheritdoc />
    public void Fill(Span<byte> destination) => RandomNumberGenerator.Fill(destination);
}
