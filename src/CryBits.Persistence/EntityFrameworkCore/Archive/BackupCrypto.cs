using System.Security.Cryptography;
using System.Text;
using CryBits.Core.Results;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Authenticated encryption of a backup payload with a password.
/// </summary>
/// <remarks>
/// The key is derived with PBKDF2-HMAC-SHA256 and the payload is sealed with AES-256-GCM, so a wrong
/// password or an edited byte fails the authentication tag instead of decoding to corrupted data.
/// The nonce is fresh for every write; the header is authenticated as associated data.
/// </remarks>
public static class BackupCrypto
{
    private const int KeyBytes = 32;
    private const int SaltBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int Iterations = 210_000;

    /// <summary>Encrypts a payload with a password.</summary>
    /// <param name="payload">The bytes to protect.</param>
    /// <param name="password">The password; must not be empty.</param>
    /// <returns>A self-contained encrypted blob: iterations, salt, nonce, ciphertext and tag.</returns>
    /// <exception cref="ArgumentException"><paramref name="password"/> is empty.</exception>
    public static byte[] Encrypt(ReadOnlySpan<byte> payload, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var key = DeriveKey(password, salt, Iterations);
        var ciphertext = new byte[payload.Length];
        var tag = new byte[TagBytes];

        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Encrypt(nonce, payload, ciphertext, tag, Header(Iterations, salt));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        var output = new byte[4 + SaltBytes + NonceBytes + ciphertext.Length + TagBytes];
        var span = output.AsSpan();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(span, Iterations);
        salt.CopyTo(span[4..]);
        nonce.CopyTo(span[(4 + SaltBytes)..]);
        ciphertext.CopyTo(span[(4 + SaltBytes + NonceBytes)..]);
        tag.CopyTo(span[(4 + SaltBytes + NonceBytes + ciphertext.Length)..]);
        return output;
    }

    /// <summary>Decrypts a blob produced by <see cref="Encrypt"/>.</summary>
    /// <param name="blob">The encrypted blob.</param>
    /// <param name="password">The password.</param>
    /// <returns>The original payload, or a wrong-password failure when authentication fails.</returns>
    /// <exception cref="ArgumentException"><paramref name="password"/> is empty.</exception>
    public static Result<byte[]> Decrypt(ReadOnlySpan<byte> blob, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        const int HeaderBytes = 4 + SaltBytes + NonceBytes;
        if (blob.Length < HeaderBytes + TagBytes)
        {
            return Result<byte[]>.Fail(BackupErrors.InvalidFormatError("The encrypted backup payload is too short."));
        }

        var iterations = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(blob);
        if (iterations is < 10_000 or > 10_000_000)
        {
            return Result<byte[]>.Fail(
                BackupErrors.InvalidFormatError("The encrypted backup header carries an invalid key derivation cost.")
            );
        }

        var salt = blob.Slice(4, SaltBytes);
        var nonce = blob.Slice(4 + SaltBytes, NonceBytes);
        var tag = blob.Slice(blob.Length - TagBytes, TagBytes);
        var ciphertext = blob.Slice(HeaderBytes, blob.Length - HeaderBytes - TagBytes);
        var plaintext = new byte[ciphertext.Length];
        var key = DeriveKey(password, salt, iterations);

        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, Header(iterations, salt));
            return Result<byte[]>.Ok(plaintext);
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            return Result<byte[]>.Fail(
                BackupErrors.WrongPasswordError(
                    "The backup could not be decrypted with the supplied password; the password is wrong or the file was changed."
                )
            );
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] DeriveKey(string password, ReadOnlySpan<byte> salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            KeyBytes
        );

    private static byte[] Header(int iterations, ReadOnlySpan<byte> salt)
    {
        var header = new byte[4 + SaltBytes];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, iterations);
        salt.CopyTo(header.AsSpan(4));
        return header;
    }
}
