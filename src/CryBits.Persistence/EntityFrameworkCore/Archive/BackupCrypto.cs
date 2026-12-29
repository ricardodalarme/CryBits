using System.Buffers.Binary;
using System.Security.Cryptography;
using CryBits.Core.Results;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Authenticated encryption of a backup payload with a password.
/// </summary>
/// <remarks>
/// The key is derived with PBKDF2-HMAC-SHA256 and the payload is sealed with AES-256-GCM in authenticated
/// chunks, so a wrong password, truncated stream, or edited byte fails the authentication tag instead of
/// decoding to corrupted data. The nonce is fresh for every write and unique per chunk; the header and chunk
/// metadata are authenticated as associated data.
/// </remarks>
public static class BackupCrypto
{
    private const int KeyBytes = 32;
    private const int SaltBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int Iterations = 210_000;
    private const int DefaultChunkBytes = 64 * 1024;
    private const int MaxChunkBytes = 4 * 1024 * 1024;
    private const int StreamHeaderBytes = 4 + SaltBytes + NonceBytes + 4;

    /// <summary>Streams authenticated chunked AES-256-GCM encryption from <paramref name="input"/> to <paramref name="output"/>.</summary>
    /// <param name="input">The plaintext stream to encrypt.</param>
    /// <param name="output">The destination stream for the encrypted framing.</param>
    /// <param name="password">The password; must not be empty.</param>
    /// <param name="cancellationToken">Cancels the I/O.</param>
    public static async Task EncryptStreamAsync(
        Stream input,
        Stream output,
        string password,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var baseNonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var key = DeriveKey(password, salt, Iterations);
        byte[]? plaintext = null;

        try
        {
            var header = new byte[StreamHeaderBytes];
            BinaryPrimitives.WriteInt32BigEndian(header, Iterations);
            salt.CopyTo(header.AsSpan(4));
            baseNonce.CopyTo(header.AsSpan(4 + SaltBytes));
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4 + SaltBytes + NonceBytes), DefaultChunkBytes);
            await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);

            plaintext = new byte[DefaultChunkBytes];
            var ciphertext = new byte[DefaultChunkBytes];
            var tag = new byte[TagBytes];
            var chunkHeader = new byte[4];
            var nonce = new byte[NonceBytes];
            var aad = new byte[4 + SaltBytes + 4 + 8 + 1];

            using var aes = new AesGcm(key, TagBytes);
            ulong chunkIndex = 0;
            while (true)
            {
                var read = await ReadFullChunkAsync(input, plaintext, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                DeriveChunkNonce(baseNonce, chunkIndex, nonce);
                BuildChunkAad(Iterations, salt, DefaultChunkBytes, chunkIndex, isFinal: false, aad);
                aes.Encrypt(nonce, plaintext.AsSpan(0, read), ciphertext.AsSpan(0, read), tag, aad);

                BinaryPrimitives.WriteInt32BigEndian(chunkHeader, read);
                await output.WriteAsync(chunkHeader, cancellationToken).ConfigureAwait(false);
                await output.WriteAsync(ciphertext.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                await output.WriteAsync(tag, cancellationToken).ConfigureAwait(false);
                chunkIndex++;
            }

            // Authenticated zero-length final sentinel prevents silent truncation.
            DeriveChunkNonce(baseNonce, chunkIndex, nonce);
            BuildChunkAad(Iterations, salt, DefaultChunkBytes, chunkIndex, isFinal: true, aad);
            aes.Encrypt(nonce, plaintext.AsSpan(0, 0), ciphertext.AsSpan(0, 0), tag, aad);

            BinaryPrimitives.WriteInt32BigEndian(chunkHeader, 0);
            await output.WriteAsync(chunkHeader, cancellationToken).ConfigureAwait(false);
            await output.WriteAsync(tag, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    /// <summary>Streams authenticated chunked AES-256-GCM decryption from <paramref name="input"/> to <paramref name="output"/>.</summary>
    /// <param name="input">The encrypted stream positioned after the outer package header.</param>
    /// <param name="output">The destination stream for decrypted plaintext.</param>
    /// <param name="password">The password; must not be empty.</param>
    /// <param name="cancellationToken">Cancels the I/O.</param>
    /// <returns>Success, or a stable invalid-format or wrong-password failure.</returns>
    public static async Task<Result> DecryptStreamAsync(
        Stream input,
        Stream output,
        string password,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var header = new byte[StreamHeaderBytes];
        if (!await TryReadExactAsync(input, header, cancellationToken).ConfigureAwait(false))
        {
            return Result.Fail(BackupErrors.InvalidFormatError("The encrypted backup payload is too short."));
        }

        var iterations = BinaryPrimitives.ReadInt32BigEndian(header);
        if (iterations is < 10_000 or > 10_000_000)
        {
            return Result.Fail(
                BackupErrors.InvalidFormatError("The encrypted backup header carries an invalid key derivation cost.")
            );
        }

        var salt = header.AsSpan(4, SaltBytes).ToArray();
        var baseNonce = header.AsSpan(4 + SaltBytes, NonceBytes).ToArray();
        var chunkSize = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4 + SaltBytes + NonceBytes));
        if (chunkSize is <= 0 or > MaxChunkBytes)
        {
            return Result.Fail(
                BackupErrors.InvalidFormatError("The encrypted backup header carries an invalid chunk size.")
            );
        }

        var key = DeriveKey(password, salt, iterations);
        byte[]? plaintext = null;

        try
        {
            var ciphertext = new byte[chunkSize];
            plaintext = new byte[chunkSize];
            var tag = new byte[TagBytes];
            var chunkHeader = new byte[4];
            var nonce = new byte[NonceBytes];
            var aad = new byte[4 + SaltBytes + 4 + 8 + 1];

            using var aes = new AesGcm(key, TagBytes);
            ulong chunkIndex = 0;
            while (true)
            {
                if (!await TryReadExactAsync(input, chunkHeader, cancellationToken).ConfigureAwait(false))
                {
                    return Result.Fail(
                        BackupErrors.WrongPasswordError(
                            "The backup could not be decrypted with the supplied password; the password is wrong or the file was changed."
                        )
                    );
                }

                var length = BinaryPrimitives.ReadInt32BigEndian(chunkHeader);
                if (length < 0 || length > chunkSize)
                {
                    return Result.Fail(
                        BackupErrors.InvalidFormatError("The encrypted backup chunk length is invalid.")
                    );
                }

                if (
                    length > 0
                    && !await TryReadExactAsync(input, ciphertext.AsMemory(0, length), cancellationToken)
                        .ConfigureAwait(false)
                )
                {
                    return Result.Fail(
                        BackupErrors.WrongPasswordError(
                            "The backup could not be decrypted with the supplied password; the password is wrong or the file was changed."
                        )
                    );
                }

                if (!await TryReadExactAsync(input, tag, cancellationToken).ConfigureAwait(false))
                {
                    return Result.Fail(
                        BackupErrors.WrongPasswordError(
                            "The backup could not be decrypted with the supplied password; the password is wrong or the file was changed."
                        )
                    );
                }

                var isFinal = length == 0;
                DeriveChunkNonce(baseNonce, chunkIndex, nonce);
                BuildChunkAad(iterations, salt, chunkSize, chunkIndex, isFinal, aad);
                aes.Decrypt(nonce, ciphertext.AsSpan(0, length), tag, plaintext.AsSpan(0, length), aad);

                if (isFinal)
                {
                    // Any trailing byte after the authenticated final chunk indicates tampering.
                    var trailing = new byte[1];
                    if (await input.ReadAsync(trailing, cancellationToken).ConfigureAwait(false) != 0)
                    {
                        return Result.Fail(
                            BackupErrors.WrongPasswordError(
                                "The backup could not be decrypted with the supplied password; the password is wrong or the file was changed."
                            )
                        );
                    }

                    return Result.Ok();
                }

                await output.WriteAsync(plaintext.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
                chunkIndex++;
            }
        }
        catch (CryptographicException)
        {
            return Result.Fail(
                BackupErrors.WrongPasswordError(
                    "The backup could not be decrypted with the supplied password; the password is wrong or the file was changed."
                )
            );
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private static async Task<int> ReadFullChunkAsync(Stream input, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await input.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static async Task<bool> TryReadExactAsync(
        Stream input,
        Memory<byte> buffer,
        CancellationToken cancellationToken
    )
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await input.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    private static void DeriveChunkNonce(ReadOnlySpan<byte> baseNonce, ulong chunkIndex, Span<byte> destination)
    {
        baseNonce.CopyTo(destination);
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(counter, chunkIndex);
        for (var i = 0; i < 8; i++)
        {
            destination[4 + i] ^= counter[i];
        }
    }

    private static void BuildChunkAad(
        int iterations,
        ReadOnlySpan<byte> salt,
        int chunkSize,
        ulong chunkIndex,
        bool isFinal,
        Span<byte> destination
    )
    {
        BinaryPrimitives.WriteInt32BigEndian(destination, iterations);
        salt.CopyTo(destination[4..]);
        BinaryPrimitives.WriteInt32BigEndian(destination[(4 + SaltBytes)..], chunkSize);
        BinaryPrimitives.WriteUInt64BigEndian(destination[(4 + SaltBytes + 4)..], chunkIndex);
        destination[4 + SaltBytes + 4 + 8] = isFinal ? (byte)1 : (byte)0;
    }

    private static byte[] DeriveKey(string password, ReadOnlySpan<byte> salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password.AsSpan(), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
}
