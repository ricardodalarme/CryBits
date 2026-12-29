using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Security;

/// <summary>The clear header fields of a version 1 connect token.</summary>
/// <param name="KeyId">The server token key id that encrypted the token.</param>
/// <param name="ExpiresAtUtcMs">The token expiry in Unix milliseconds since 1970-01-01T00:00:00Z.</param>
/// <param name="Nonce">The 12-byte AES-GCM nonce for the private part.</param>
/// <param name="TokenId">The 16-byte single-use identifier.</param>
public readonly record struct ConnectTokenHeader(
    byte KeyId,
    ulong ExpiresAtUtcMs,
    ReadOnlyMemory<byte> Nonce,
    Guid TokenId
)
{
    /// <summary>The token format version carried by the header.</summary>
    public const byte Version = 1;
}

/// <summary>The decrypted private part of a connect token.</summary>
/// <remarks>
/// The root keys are owned by this object and zeroed by <see cref="Dispose"/>. Diagnostics never print
/// the keys, token identifiers or bound address; <see cref="ToString"/> names the type only.
/// </remarks>
public sealed class ConnectTokenContents : IDisposable
{
    private readonly byte[] _clientToServerRootKey;
    private readonly byte[] _serverToClientRootKey;
    private bool _disposed;

    internal ConnectTokenContents(
        Guid accountId,
        long credentialVersion,
        CanonicalClientAddress boundClientAddress,
        byte[] clientToServerRootKey,
        byte[] serverToClientRootKey
    )
    {
        AccountId = accountId;
        CredentialVersion = credentialVersion;
        BoundClientAddress = boundClientAddress;
        _clientToServerRootKey = clientToServerRootKey;
        _serverToClientRootKey = serverToClientRootKey;
    }

    /// <summary>The authenticated account.</summary>
    public Guid AccountId { get; }

    /// <summary>The account version the token was issued for.</summary>
    public long CredentialVersion { get; }

    /// <summary>The canonical client address the token is bound to.</summary>
    public CanonicalClientAddress BoundClientAddress { get; }

    /// <summary>The client-to-server root key (32 bytes).</summary>
    /// <exception cref="ObjectDisposedException">The material was zeroed.</exception>
    public ReadOnlyMemory<byte> ClientToServerRootKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _clientToServerRootKey;
        }
    }

    /// <summary>The server-to-client root key (32 bytes).</summary>
    /// <exception cref="ObjectDisposedException">The material was zeroed.</exception>
    public ReadOnlyMemory<byte> ServerToClientRootKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _serverToClientRootKey;
        }
    }

    /// <summary>Zeroes both root keys.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CryptographicOperations.ZeroMemory(_clientToServerRootKey);
        CryptographicOperations.ZeroMemory(_serverToClientRootKey);
    }

    /// <summary>Names the type only so key material never reaches a log.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(ConnectTokenContents);
}

/// <summary>The exact wire layout, validation and decryption of a version 1 connect token.</summary>
/// <remarks>
/// Token layout: a 38-byte clear header (version, key id, expiry, 12-byte nonce, 16-byte token id),
/// then 109 or 113 bytes of AES-256-GCM ciphertext and tag. The plaintext is the account id, credential
/// version, canonical bound address and the two 32-byte root keys. The associated data is the ASCII
/// domain <see cref="AssociatedDataDomain"/> followed by the 38 header bytes.
/// </remarks>
public static class ConnectTokenCodec
{
    /// <summary>The ASCII domain that prefixes the token associated data.</summary>
    public const string AssociatedDataDomain = "CryBits/1/connect-token";

    /// <summary>The ASCII domain that labels the per-token encryption key HKDF.</summary>
    public const string TokenEncryptionKeyLabel = "CryBits/1/token-encrypt";

    /// <summary>The clear header size in bytes.</summary>
    public const int HeaderSize = 38;

    /// <summary>The AES-GCM nonce size in bytes.</summary>
    public const int NonceSize = 12;

    /// <summary>The AES-GCM tag size in bytes.</summary>
    public const int TagSize = 16;

    /// <summary>The exact token size for an IPv4 bound address.</summary>
    public const int IpV4TokenSize = 147;

    /// <summary>The exact token size for an IPv6 <c>/64</c> bound address.</summary>
    public const int IpV6TokenSize = 151;

    private const int KeyIdOffset = 1;
    private const int ExpiresOffset = 2;
    private const int NonceOffset = 10;
    private const int TokenIdOffset = 22;

    /// <summary>Returns whether a length is one of the two exact token sizes.</summary>
    /// <param name="length">The candidate length.</param>
    /// <returns><see langword="true"/> for 147 or 151 bytes.</returns>
    public static bool IsExactTokenLength(int length) => length is IpV4TokenSize or IpV6TokenSize;

    /// <summary>Reads the clear header without decrypting.</summary>
    /// <param name="token">The complete token bytes.</param>
    /// <param name="header">The parsed header when valid.</param>
    /// <returns><see langword="true"/> when length, version, key id and expiry are plausible.</returns>
    public static bool TryParseHeader(ReadOnlySpan<byte> token, out ConnectTokenHeader header)
    {
        header = default;
        if (!IsExactTokenLength(token.Length) || token[0] != ConnectTokenHeader.Version)
        {
            return false;
        }

        var keyId = token[KeyIdOffset];
        if (keyId == 0)
        {
            return false;
        }

        var expires = BinaryPrimitives.ReadUInt64LittleEndian(token[ExpiresOffset..]);
        if (expires == 0)
        {
            return false;
        }

        var nonce = token.Slice(NonceOffset, NonceSize).ToArray();
        var tokenId = new Guid(token.Slice(TokenIdOffset, 16));
        header = new ConnectTokenHeader(keyId, expires, nonce, tokenId);
        return true;
    }

    /// <summary>Reads the expected total token size for an address family.</summary>
    /// <param name="addressFamily">The family byte read after decryption.</param>
    /// <returns>The expected total size, or zero when the family is unknown.</returns>
    public static int ExpectedTokenSize(byte addressFamily) =>
        addressFamily switch
        {
            CanonicalClientAddress.IpV4Family => IpV4TokenSize,
            CanonicalClientAddress.IpV6Family => IpV6TokenSize,
            _ => 0,
        };

    /// <summary>Derives the per-token AES-GCM key from a server token key and the token nonce and id.</summary>
    /// <param name="tokenKey">The 32-byte server token key selected by the key id.</param>
    /// <param name="nonce">The 12-byte token nonce.</param>
    /// <param name="tokenId">The 16-byte token id.</param>
    /// <param name="destination">A 32-byte destination buffer.</param>
    /// <exception cref="ArgumentOutOfRangeException">An input has the wrong size.</exception>
    public static void DeriveTokenEncryptionKey(
        ReadOnlySpan<byte> tokenKey,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> tokenId,
        Span<byte> destination
    )
    {
        if (tokenKey.Length != 32)
        {
            throw new ArgumentOutOfRangeException(nameof(tokenKey), tokenKey.Length, "A token key is 32 bytes.");
        }

        if (nonce.Length != NonceSize)
        {
            throw new ArgumentOutOfRangeException(nameof(nonce), nonce.Length, "A token nonce is 12 bytes.");
        }

        if (tokenId.Length != 16)
        {
            throw new ArgumentOutOfRangeException(nameof(tokenId), tokenId.Length, "A token id is 16 bytes.");
        }

        if (destination.Length != 32)
        {
            throw new ArgumentOutOfRangeException(
                nameof(destination),
                destination.Length,
                "The derived key is 32 bytes."
            );
        }

        Span<byte> salt = stackalloc byte[NonceSize + 16];
        nonce.CopyTo(salt);
        tokenId.CopyTo(salt[NonceSize..]);

        Span<byte> info = stackalloc byte[TokenEncryptionKeyLabel.Length];
        _ = Encoding.ASCII.GetBytes(TokenEncryptionKeyLabel, info);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, tokenKey, destination, salt, info);
    }

    /// <summary>Decrypts and validates a token with the selected server key.</summary>
    /// <param name="token">The complete token bytes.</param>
    /// <param name="tokenKey">The 32-byte server token key for the header's key id.</param>
    /// <param name="contents">The decrypted material when successful.</param>
    /// <returns><see langword="true"/> when the token authenticated and every field is consistent.</returns>
    public static bool TryOpen(
        ReadOnlySpan<byte> token,
        ReadOnlySpan<byte> tokenKey,
        out ConnectTokenContents? contents
    )
    {
        contents = null;
        if (!TryParseHeader(token, out var header))
        {
            return false;
        }

        var nonce = token.Slice(NonceOffset, NonceSize);
        var tokenId = token.Slice(TokenIdOffset, 16);
        Span<byte> derived = stackalloc byte[32];
        DeriveTokenEncryptionKey(tokenKey, nonce, tokenId, derived);

        var ciphertext = token[HeaderSize..^TagSize];
        var tag = token[^TagSize..];
        Span<byte> plaintext = stackalloc byte[97];

        var associatedLength = Encoding.ASCII.GetByteCount(AssociatedDataDomain) + HeaderSize;
        Span<byte> associated = stackalloc byte[associatedLength];
        _ = Encoding.ASCII.GetBytes(AssociatedDataDomain, associated);
        token[..HeaderSize].CopyTo(associated[AssociatedDataDomain.Length..]);

        bool authenticated;
        using (var aes = new AesGcm(derived, TagSize))
        {
            try
            {
                aes.Decrypt(nonce, ciphertext, tag, plaintext[..ciphertext.Length], associated);
                authenticated = true;
            }
            catch (AuthenticationTagMismatchException)
            {
                authenticated = false;
            }
        }

        if (!authenticated)
        {
            CryptographicOperations.ZeroMemory(derived);
            CryptographicOperations.ZeroMemory(plaintext);
            return false;
        }

        var ok = TryParsePlaintext(plaintext[..ciphertext.Length], token.Length, out var parsed);
        CryptographicOperations.ZeroMemory(plaintext);
        CryptographicOperations.ZeroMemory(derived);
        if (!ok || parsed is null)
        {
            return false;
        }

        contents = parsed;
        return true;
    }

    internal static byte[] Encode(
        ReadOnlySpan<byte> serverTokenKey,
        byte keyId,
        ulong expiresAtUtcMs,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> tokenId,
        Guid accountId,
        long credentialVersion,
        CanonicalClientAddress boundAddress,
        ReadOnlySpan<byte> clientToServerRootKey,
        ReadOnlySpan<byte> serverToClientRootKey
    )
    {
        var plaintextLength = 16 + 8 + boundAddress.Size + 32 + 32;
        var total = HeaderSize + plaintextLength + TagSize;

        var token = new byte[total];
        token[0] = ConnectTokenHeader.Version;
        token[KeyIdOffset] = keyId;
        BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(ExpiresOffset), expiresAtUtcMs);
        nonce.CopyTo(token.AsSpan(NonceOffset, NonceSize));
        tokenId.CopyTo(token.AsSpan(TokenIdOffset, 16));

        Span<byte> plaintext = stackalloc byte[97];
        _ = accountId.TryWriteBytes(plaintext[..16]);
        BinaryPrimitives.WriteInt64LittleEndian(plaintext[16..], credentialVersion);
        var familyAndAddress = boundAddress.WriteTo(plaintext[24..]);
        var rootsOffset = 24 + familyAndAddress;
        clientToServerRootKey.CopyTo(plaintext[rootsOffset..]);
        serverToClientRootKey.CopyTo(plaintext[(rootsOffset + 32)..]);

        Span<byte> associated = stackalloc byte[AssociatedDataDomain.Length + HeaderSize];
        _ = Encoding.ASCII.GetBytes(AssociatedDataDomain, associated);
        token.AsSpan(0, HeaderSize).CopyTo(associated[AssociatedDataDomain.Length..]);

        Span<byte> derived = stackalloc byte[32];
        DeriveTokenEncryptionKey(serverTokenKey, nonce, tokenId, derived);
        var ciphertext = token.AsSpan(HeaderSize, plaintextLength);
        var tag = token.AsSpan(HeaderSize + plaintextLength, TagSize);
        using (var aes = new AesGcm(derived, TagSize))
        {
            aes.Encrypt(nonce, plaintext[..plaintextLength], ciphertext, tag, associated);
        }

        CryptographicOperations.ZeroMemory(derived);
        CryptographicOperations.ZeroMemory(plaintext);
        return token;
    }

    private static bool TryParsePlaintext(
        ReadOnlySpan<byte> plaintext,
        int tokenLength,
        out ConnectTokenContents? contents
    )
    {
        contents = null;
        if (plaintext.Length < 25)
        {
            return false;
        }

        var accountId = new Guid(plaintext[..16]);
        var credentialVersion = BinaryPrimitives.ReadInt64LittleEndian(plaintext[16..]);
        var family = plaintext[24];
        var addressSize = family switch
        {
            CanonicalClientAddress.IpV4Family => CanonicalClientAddress.IpV4Size,
            CanonicalClientAddress.IpV6Family => CanonicalClientAddress.IpV6Size,
            _ => 0,
        };

        if (addressSize == 0)
        {
            return false;
        }

        var rootsOffset = 24 + addressSize;
        var expectedPlaintext = rootsOffset + 64;
        if (plaintext.Length != expectedPlaintext || ExpectedTokenSize(family) != tokenLength)
        {
            return false;
        }

        if (!CanonicalClientAddress.TryRead(plaintext.Slice(24, addressSize), out var boundAddress))
        {
            return false;
        }

        var clientRoot = plaintext.Slice(rootsOffset, 32).ToArray();
        var serverRoot = plaintext.Slice(rootsOffset + 32, 32).ToArray();
        contents = new ConnectTokenContents(accountId, credentialVersion, boundAddress, clientRoot, serverRoot);
        return true;
    }
}
