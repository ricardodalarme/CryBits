using System.Security.Cryptography;

namespace CryBits.Networking.Security;

/// <summary>
/// HKDF-SHA256 key labels for the token handshake and encrypted payload directions.
/// </summary>
/// <remarks>
/// Only <see cref="HKDF"/> and <see cref="HashAlgorithmName.SHA256"/> are used. The salt is always the
/// exact concatenation <c>clientSalt || serverNonce</c> (8 + 8 bytes, client first); the root key of the
/// direction is the input key. Handshake and packet labels are disjoint, so a handshake nonce sequence
/// never crosses the payload nonce space.
/// </remarks>
public static class TokenKeySchedule
{
    /// <summary>The output length of every derived key, in bytes.</summary>
    public const int KeySize = 32;

    /// <summary>The encoded size of the HKDF salt: 8-byte client salt then 8-byte server nonce.</summary>
    public const int SaltSize = 16;

    /// <summary>The handshake client-to-server key label.</summary>
    public const string HandshakeClientToServerLabel = "CryBits/1/handshake-c2s";

    /// <summary>The handshake server-to-client key label.</summary>
    public const string HandshakeServerToClientLabel = "CryBits/1/handshake-s2c";

    /// <summary>The packet client-to-server key label.</summary>
    public const string PacketClientToServerLabel = "CryBits/1/packet-c2s";

    /// <summary>The packet server-to-client key label.</summary>
    public const string PacketServerToClientLabel = "CryBits/1/packet-s2c";

    /// <summary>Derives one 32-byte key from a root key, client salt, server nonce and label.</summary>
    /// <param name="rootKey">The 32-byte direction root key.</param>
    /// <param name="clientSalt">The 8-byte client salt.</param>
    /// <param name="serverNonce">The 8-byte server nonce.</param>
    /// <param name="label">The ASCII info label without a terminator.</param>
    /// <param name="destination">A 32-byte destination buffer.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value has the wrong size.</exception>
    public static void Derive(
        ReadOnlySpan<byte> rootKey,
        ReadOnlySpan<byte> clientSalt,
        ReadOnlySpan<byte> serverNonce,
        string label,
        Span<byte> destination
    )
    {
        if (rootKey.Length != KeySize)
        {
            throw new ArgumentOutOfRangeException(nameof(rootKey), rootKey.Length, "A root key is 32 bytes.");
        }

        if (clientSalt.Length != 8)
        {
            throw new ArgumentOutOfRangeException(nameof(clientSalt), clientSalt.Length, "A client salt is 8 bytes.");
        }

        if (serverNonce.Length != 8)
        {
            throw new ArgumentOutOfRangeException(
                nameof(serverNonce),
                serverNonce.Length,
                "A server nonce is 8 bytes."
            );
        }

        if (destination.Length != KeySize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(destination),
                destination.Length,
                "A derived key is 32 bytes."
            );
        }

        Span<byte> salt = stackalloc byte[SaltSize];
        clientSalt.CopyTo(salt);
        serverNonce.CopyTo(salt[8..]);

        Span<byte> info = stackalloc byte[System.Text.Encoding.ASCII.GetByteCount(label)];
        _ = System.Text.Encoding.ASCII.GetBytes(label, info);

        HKDF.DeriveKey(HashAlgorithmName.SHA256, rootKey, destination, salt, info);
    }

    /// <summary>Derives all four keys for one connection.</summary>
    /// <param name="clientToServerRootKey">The client-to-server root key.</param>
    /// <param name="serverToClientRootKey">The server-to-client root key.</param>
    /// <param name="clientSalt">The client salt.</param>
    /// <param name="serverNonce">The server nonce.</param>
    /// <param name="handshakeClientToServer">Receives the handshake c2s key.</param>
    /// <param name="handshakeServerToClient">Receives the handshake s2c key.</param>
    /// <param name="packetClientToServer">Receives the packet c2s key.</param>
    /// <param name="packetServerToClient">Receives the packet s2c key.</param>
    public static void DeriveConnectionKeys(
        ReadOnlySpan<byte> clientToServerRootKey,
        ReadOnlySpan<byte> serverToClientRootKey,
        ReadOnlySpan<byte> clientSalt,
        ReadOnlySpan<byte> serverNonce,
        Span<byte> handshakeClientToServer,
        Span<byte> handshakeServerToClient,
        Span<byte> packetClientToServer,
        Span<byte> packetServerToClient
    )
    {
        Derive(clientToServerRootKey, clientSalt, serverNonce, HandshakeClientToServerLabel, handshakeClientToServer);
        Derive(serverToClientRootKey, clientSalt, serverNonce, HandshakeServerToClientLabel, handshakeServerToClient);
        Derive(clientToServerRootKey, clientSalt, serverNonce, PacketClientToServerLabel, packetClientToServer);
        Derive(serverToClientRootKey, clientSalt, serverNonce, PacketServerToClientLabel, packetServerToClient);
    }
}
