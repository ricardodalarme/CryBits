using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CryBits.Networking.Security;

/// <summary>
/// The exact wire format of the encrypted token handshake records.
/// </summary>
/// <remarks>
/// Each record has a 34-byte clear header: one type byte, one version byte, an eight-byte little-endian
/// sequence, the 16-byte token id and the eight-byte server nonce. The body is an eight-byte marker
/// encrypted with AES-256-GCM under the direction's handshake key, followed by a 16-byte tag. The
/// nonce is four zero bytes plus the sequence; the associated data is the whole 34-byte clear header.
/// The total record size is 58 bytes.
/// </remarks>
public static class TokenHandshakeRecords
{
    /// <summary>The token challenge record type.</summary>
    public const byte ChallengeType = 1;

    /// <summary>The token response record type.</summary>
    public const byte ResponseType = 2;

    /// <summary>The handshake record version.</summary>
    public const byte Version = 1;

    /// <summary>The clear header size in bytes.</summary>
    public const int HeaderSize = 34;

    /// <summary>The fixed plaintext marker size in bytes.</summary>
    public const int MarkerSize = 8;

    /// <summary>The GCM tag size in bytes.</summary>
    public const int TagSize = 16;

    /// <summary>The exact record size in bytes.</summary>
    public const int RecordSize = HeaderSize + MarkerSize + TagSize;

    private static readonly byte[] ChallengeMarker = Encoding.ASCII.GetBytes("CBCHAL01");
    private static readonly byte[] ResponseMarker = Encoding.ASCII.GetBytes("CBTOKRSP");

    /// <summary>Builds the first server-to-client challenge record at sequence zero.</summary>
    /// <param name="serverToClientHandshakeKey">The 32-byte handshake server-to-client key.</param>
    /// <param name="tokenId">The 16-byte token id.</param>
    /// <param name="serverNonce">The 8-byte server nonce.</param>
    /// <returns>The exact 58-byte record.</returns>
    public static byte[] CreateChallenge(
        ReadOnlySpan<byte> serverToClientHandshakeKey,
        ReadOnlySpan<byte> tokenId,
        ReadOnlySpan<byte> serverNonce) =>
        Create(ChallengeType, 0, serverToClientHandshakeKey, tokenId, serverNonce, ChallengeMarker);

    /// <summary>Builds the first client-to-server response record at sequence zero.</summary>
    /// <param name="clientToServerHandshakeKey">The 32-byte handshake client-to-server key.</param>
    /// <param name="tokenId">The 16-byte token id.</param>
    /// <param name="serverNonce">The 8-byte server nonce.</param>
    /// <returns>The exact 58-byte record.</returns>
    public static byte[] CreateResponse(
        ReadOnlySpan<byte> clientToServerHandshakeKey,
        ReadOnlySpan<byte> tokenId,
        ReadOnlySpan<byte> serverNonce) =>
        Create(ResponseType, 0, clientToServerHandshakeKey, tokenId, serverNonce, ResponseMarker);

    /// <summary>Reads a record's clear header without decrypting.</summary>
    /// <param name="record">The complete record bytes.</param>
    /// <param name="type">The record type.</param>
    /// <param name="sequence">The clear sequence.</param>
    /// <param name="tokenId">The named token.</param>
    /// <param name="serverNonce">The echoed server nonce.</param>
    /// <returns><see langword="true"/> when the length, version, type and sequence are plausible.</returns>
    public static bool TryReadHeader(
        ReadOnlySpan<byte> record,
        out byte type,
        out ulong sequence,
        out Guid tokenId,
        out byte[] serverNonce)
    {
        type = 0;
        sequence = 0;
        tokenId = Guid.Empty;
        serverNonce = [];
        if (record.Length != RecordSize || record[1] != Version)
        {
            return false;
        }

        type = record[0];
        if (type is not (ChallengeType or ResponseType))
        {
            return false;
        }

        sequence = BinaryPrimitives.ReadUInt64LittleEndian(record[2..]);
        tokenId = new Guid(record.Slice(10, 16));
        serverNonce = record.Slice(26, 8).ToArray();
        return true;
    }

    /// <summary>Authenticates and decrypts a handshake record and checks its marker.</summary>
    /// <param name="record">The complete record bytes.</param>
    /// <param name="key">The 32-byte direction handshake key.</param>
    /// <param name="expectedType">The expected record type.</param>
    /// <param name="expectedSequence">The expected strict in-order sequence.</param>
    /// <param name="expectedTokenId">The expected token id.</param>
    /// <returns><see langword="true"/> when type, sequence, token id, tag and marker all verify.</returns>
    public static bool TryOpen(
        ReadOnlySpan<byte> record,
        ReadOnlySpan<byte> key,
        byte expectedType,
        ulong expectedSequence,
        Guid expectedTokenId)
    {
        if (!TryReadHeader(record, out byte type, out ulong sequence, out Guid tokenId, out _))
        {
            return false;
        }

        if (type != expectedType || sequence != expectedSequence || tokenId != expectedTokenId)
        {
            return false;
        }

        ReadOnlySpan<byte> header = record[..HeaderSize];
        ReadOnlySpan<byte> ciphertext = record.Slice(HeaderSize, MarkerSize);
        ReadOnlySpan<byte> tag = record[^TagSize..];
        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], expectedSequence);
        Span<byte> marker = stackalloc byte[MarkerSize];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, marker, header);
        }
        catch (AuthenticationTagMismatchException)
        {
            CryptographicOperations.ZeroMemory(marker);
            return false;
        }

        ReadOnlySpan<byte> expected = expectedType == ChallengeType ? ChallengeMarker : ResponseMarker;
        bool ok = CryptographicOperations.FixedTimeEquals(marker, expected);
        CryptographicOperations.ZeroMemory(marker);
        return ok;
    }

    private static byte[] Create(
        byte type,
        ulong sequence,
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> tokenId,
        ReadOnlySpan<byte> serverNonce,
        ReadOnlySpan<byte> marker)
    {
        if (key.Length != 32)
        {
            throw new ArgumentOutOfRangeException(nameof(key), key.Length, "A handshake key is 32 bytes.");
        }

        if (tokenId.Length != 16 || serverNonce.Length != 8)
        {
            throw new ArgumentOutOfRangeException(nameof(tokenId), "A handshake record needs a 16-byte id and 8-byte nonce.");
        }

        var record = new byte[RecordSize];
        record[0] = type;
        record[1] = Version;
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(2), sequence);
        tokenId.CopyTo(record.AsSpan(10));
        serverNonce.CopyTo(record.AsSpan(26));

        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], sequence);
        Span<byte> ciphertext = record.AsSpan(HeaderSize, MarkerSize);
        Span<byte> tag = record.AsSpan(HeaderSize + MarkerSize, TagSize);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, marker, ciphertext, tag, record.AsSpan(0, HeaderSize));
        return record;
    }
}
