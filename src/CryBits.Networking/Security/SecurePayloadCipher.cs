using System.Buffers.Binary;
using System.Security.Cryptography;
using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Security;

/// <summary>The exact encrypted payload envelope layout and its AES-256-GCM primitive.</summary>
/// <remarks>
/// <para>
/// One payload is wrapped as: a one-byte version/type (<c>0x11</c>), an eight-byte little-endian
/// sequence, the ciphertext (same length as the plaintext) and a 16-byte GCM tag. The overhead is
/// always <see cref="Overhead"/> = 25 bytes.
/// </para>
/// <para>
/// The nonce is four zero bytes followed by the eight-byte sequence. The associated data is the
/// version/type byte, the eight sequence bytes and the one-byte transport channel. One key is used in
/// one direction only, so the nonce space is disjoint. This type does not invent a cipher: it wraps
/// <see cref="AesGcm"/> only.
/// </para>
/// </remarks>
public sealed class SecurePayloadCipher : IDisposable
{
    /// <summary>The version and type byte of a secure payload envelope.</summary>
    public const byte EnvelopeHeaderByte = 0x11;

    /// <summary>The fixed overhead added to every encrypted payload, in bytes.</summary>
    public const int Overhead = 25;

    /// <summary>The envelope header size: one version/type byte plus eight sequence bytes.</summary>
    public const int HeaderSize = 9;

    /// <summary>The AES-GCM tag size in bytes.</summary>
    public const int TagSize = 16;

    private readonly byte[] _key;
    private readonly AesGcm _aes;
    private bool _disposed;

    /// <summary>Creates a cipher for one direction from a 32-byte key.</summary>
    /// <param name="key">The 32-byte direction packet key.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is not 32 bytes.</exception>
    public SecurePayloadCipher(ReadOnlySpan<byte> key)
    {
        if (key.Length != 32)
        {
            throw new ArgumentOutOfRangeException(nameof(key), key.Length, "A packet key is 32 bytes.");
        }

        _key = key.ToArray();
        _aes = new AesGcm(_key, TagSize);
    }

    /// <summary>Reads the sequence held by an envelope without decrypting.</summary>
    /// <param name="envelope">The complete envelope bytes.</param>
    /// <param name="sequence">The clear sequence when the header is valid.</param>
    /// <returns>
    /// <see langword="true"/> when the length, version/type byte and sequence are acceptable for a
    /// receiver. <see cref="ulong.MaxValue"/> is always refused.
    /// </returns>
    public static bool TryReadSequence(ReadOnlySpan<byte> envelope, out ulong sequence)
    {
        sequence = 0;
        if (envelope.Length < Overhead || envelope[0] != EnvelopeHeaderByte)
        {
            return false;
        }

        sequence = BinaryPrimitives.ReadUInt64LittleEndian(envelope[1..]);
        return sequence != ulong.MaxValue;
    }

    /// <summary>Encrypts one payload into a destination envelope.</summary>
    /// <param name="sequence">The per-direction sequence and nonce counter.</param>
    /// <param name="channel">The transport channel bound in the associated data.</param>
    /// <param name="plaintext">The payload bytes.</param>
    /// <param name="destination">A buffer of exactly <c>plaintext.Length + Overhead</c> bytes.</param>
    /// <exception cref="ObjectDisposedException">The cipher was disposed.</exception>
    /// <exception cref="ArgumentException">The sequence or destination is invalid.</exception>
    public void Seal(ulong sequence, ChannelKind channel, ReadOnlySpan<byte> plaintext, Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (sequence == ulong.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), "The reserved sequence value cannot be emitted.");
        }

        if (destination.Length != plaintext.Length + Overhead)
        {
            throw new ArgumentException(
                "The destination must hold the plaintext plus the fixed overhead.",
                nameof(destination)
            );
        }

        destination[0] = EnvelopeHeaderByte;
        BinaryPrimitives.WriteUInt64LittleEndian(destination[1..], sequence);

        Span<byte> associated = stackalloc byte[10];
        associated[0] = EnvelopeHeaderByte;
        BinaryPrimitives.WriteUInt64LittleEndian(associated[1..], sequence);
        associated[9] = (byte)channel;

        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], sequence);

        var ciphertext = destination.Slice(HeaderSize, plaintext.Length);
        var tag = destination.Slice(HeaderSize + plaintext.Length, TagSize);
        _aes.Encrypt(nonce, plaintext, ciphertext, tag, associated);
    }

    /// <summary>Authenticates and decrypts one envelope into a plaintext buffer.</summary>
    /// <param name="sequence">The sequence read from the envelope header.</param>
    /// <param name="channel">The channel the envelope arrived on.</param>
    /// <param name="envelope">The complete envelope bytes.</param>
    /// <param name="plaintext">A buffer of exactly <c>envelope.Length - Overhead</c> bytes.</param>
    /// <returns><see langword="false"/> when the tag does not verify.</returns>
    /// <exception cref="ObjectDisposedException">The cipher was disposed.</exception>
    /// <exception cref="ArgumentException">The destination length is wrong.</exception>
    public bool TryOpen(ulong sequence, ChannelKind channel, ReadOnlySpan<byte> envelope, Span<byte> plaintext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (envelope.Length < Overhead || plaintext.Length != envelope.Length - Overhead)
        {
            throw new ArgumentException(
                "The plaintext buffer must match the envelope length minus the overhead.",
                nameof(plaintext)
            );
        }

        if (!TryReadSequence(envelope, out var headerSequence) || headerSequence != sequence)
        {
            return false;
        }

        Span<byte> associated = stackalloc byte[10];
        associated[0] = EnvelopeHeaderByte;
        BinaryPrimitives.WriteUInt64LittleEndian(associated[1..], sequence);
        associated[9] = (byte)channel;

        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], sequence);

        var ciphertext = envelope.Slice(HeaderSize, plaintext.Length);
        var tag = envelope.Slice(HeaderSize + plaintext.Length, TagSize);
        try
        {
            _aes.Decrypt(nonce, ciphertext, tag, plaintext, associated);
            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }
    }

    /// <summary>Zeroes the key and disposes the AEAD primitive.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _aes.Dispose();
        CryptographicOperations.ZeroMemory(_key);
    }
}
