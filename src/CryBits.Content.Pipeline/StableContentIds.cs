using System.Security.Cryptography;
using System.Text;

namespace CryBits.Content.Pipeline;

/// <summary>Derives stable non-empty content identities from stable text.</summary>
internal static class StableContentIds
{
    /// <summary>Derives a deterministic non-empty UUID from stable text.</summary>
    /// <param name="seed">The stable text to hash.</param>
    /// <returns>A deterministic UUID.</returns>
    /// <exception cref="ArgumentException"><paramref name="seed"/> is empty or whitespace.</exception>
    internal static Guid Derive(string seed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seed);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        var bytes = hash.AsSpan(0, 16).ToArray();

        // Keep RFC 4122 variant/version bits while preserving determinism.
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        var id = new Guid(bytes);
        return id == Guid.Empty ? new Guid("b1a4c000-0000-4000-8000-0000000000ff") : id;
    }
}
