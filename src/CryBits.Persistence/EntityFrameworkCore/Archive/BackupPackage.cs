using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CryBits.Core.Results;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Reads and writes the outer backup package envelope and safe archive paths.
/// </summary>
/// <remarks>
/// The envelope is a small header followed by either the zip payload or an AES-256-GCM blob of it.
/// Every archive path is checked against traversal before it is extracted, because a backup file is
/// untrusted input once it has been copied or handed between machines.
/// </remarks>
internal static class BackupPackage
{
    private static readonly byte[] Magic = "CRYBKUP1"u8.ToArray();
    private const int HeaderLength = 9;
    private const byte FlagEncrypted = 0x01;

    /// <summary>Wraps the zip payload in the package envelope, encrypting it when a password is given.</summary>
    /// <param name="zip">The zip payload.</param>
    /// <param name="password">The password, or <see langword="null"/> for a plain package.</param>
    /// <returns>The package bytes.</returns>
    public static byte[] Wrap(byte[] zip, string? password)
    {
        var body = string.IsNullOrEmpty(password) ? zip : BackupCrypto.Encrypt(zip, password);
        var output = new byte[HeaderLength + body.Length];
        Magic.CopyTo(output, 0);
        output[Magic.Length] = string.IsNullOrEmpty(password) ? (byte)0 : FlagEncrypted;
        body.CopyTo(output, HeaderLength);
        return output;
    }

    /// <summary>Unwraps a package and returns the zip payload.</summary>
    /// <param name="file">The package bytes.</param>
    /// <param name="password">The supplied password, or <see langword="null"/>.</param>
    /// <returns>The zip payload, or the stable failure.</returns>
    public static Result<(byte[] Zip, bool Encrypted)> Unwrap(ReadOnlySpan<byte> file, string? password)
    {
        if (file.Length < HeaderLength || !file[..Magic.Length].SequenceEqual(Magic))
        {
            return Result<(byte[], bool)>.Fail(
                BackupErrors.InvalidFormatError("The file is not a CryBits backup package.")
            );
        }

        var flags = file[Magic.Length];
        if ((flags & ~FlagEncrypted) != 0)
        {
            return Result<(byte[], bool)>.Fail(
                BackupErrors.InvalidFormatError("The backup package uses unknown flags.")
            );
        }

        var encrypted = (flags & FlagEncrypted) != 0;
        var body = file[HeaderLength..].ToArray();
        if (!encrypted)
        {
            return Result<(byte[], bool)>.Ok((body, false));
        }

        if (string.IsNullOrEmpty(password))
        {
            return Result<(byte[], bool)>.Fail(
                BackupErrors.WrongPasswordError("This backup is password protected; supply the password.")
            );
        }

        var decrypted = BackupCrypto.Decrypt(body, password);
        return decrypted.IsFailure
            ? Result<(byte[], bool)>.Fail(decrypted.Error)
            : Result<(byte[], bool)>.Ok((decrypted.Value, true));
    }

    /// <summary>Reads the manifest from an open archive.</summary>
    /// <param name="archive">The open backup archive.</param>
    /// <returns>The manifest, or an invalid-format failure.</returns>
    public static Result<BackupManifest> ReadManifest(ZipArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);

        var entry = archive.GetEntry(BackupFormat.ManifestEntry);
        if (entry is null)
        {
            return Result<BackupManifest>.Fail(BackupErrors.InvalidFormatError("The backup package has no manifest."));
        }

        try
        {
            using var stream = entry.Open();
            var manifest = System.Text.Json.JsonSerializer.Deserialize(
                stream,
                BackupJsonContext.Default.BackupManifest
            );
            if (manifest is null || !manifest.IsSupported)
            {
                return Result<BackupManifest>.Fail(
                    BackupErrors.InvalidFormatError(
                        $"The backup manifest is unsupported (format {manifest?.FormatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "missing"})."
                    )
                );
            }

            if (string.IsNullOrWhiteSpace(manifest.DatabaseEntry) || manifest.Files.IsDefault)
            {
                return Result<BackupManifest>.Fail(
                    BackupErrors.InvalidFormatError("The backup manifest is incomplete.")
                );
            }

            return Result<BackupManifest>.Ok(manifest);
        }
        catch (Exception exception)
            when (exception is System.Text.Json.JsonException or NotSupportedException or IOException)
        {
            return Result<BackupManifest>.Fail(
                BackupErrors.InvalidFormatError("The backup manifest cannot be read: " + exception.Message)
            );
        }
    }

    /// <summary>Checks that an archive entry path stays inside the extraction root.</summary>
    /// <param name="entryPath">The entry path as stored in the archive.</param>
    /// <returns><see langword="true"/> when the path is a safe relative path.</returns>
    public static bool IsSafeEntryPath(string entryPath)
    {
        if (
            string.IsNullOrEmpty(entryPath)
            || entryPath.StartsWith('/', StringComparison.Ordinal)
            || entryPath.Contains('\\', StringComparison.Ordinal)
        )
        {
            return false;
        }

        if (entryPath.Length >= 2 && entryPath[1] == ':')
        {
            return false;
        }

        var parts = entryPath.Split('/');
        foreach (var part in parts)
        {
            if (part.Length == 0 || part == "." || part == "..")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Computes the lowercase hex SHA-256 of a stream.</summary>
    /// <param name="stream">The stream to hash from its current position to its end.</param>
    /// <returns>The lowercase hex digest.</returns>
    public static string HashStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>Computes the lowercase hex SHA-256 of a file.</summary>
    /// <param name="path">The file path.</param>
    /// <returns>The lowercase hex digest.</returns>
    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return HashStream(stream);
    }

    /// <summary>Computes the lowercase hex SHA-256 of UTF-8 text.</summary>
    /// <param name="text">The text to hash.</param>
    /// <returns>The lowercase hex digest.</returns>
    public static string HashText(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>Extracts the archive to a folder, refusing any entry that would escape it.</summary>
    /// <param name="archive">The open backup archive.</param>
    /// <param name="target">The folder to extract into.</param>
    /// <returns>Success, or a corrupt-backup failure naming the offending entry.</returns>
    public static Result ExtractTo(ZipArchive archive, string target)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        var root = Path.GetFullPath(target);
        Directory.CreateDirectory(root);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? root
            : root + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            if (name.EndsWith('/', StringComparison.Ordinal))
            {
                continue;
            }

            if (!IsSafeEntryPath(name))
            {
                return Result.Fail(BackupErrors.CorruptError($"The backup entry '{name}' escapes the restore folder."));
            }

            var destination = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Result.Fail(BackupErrors.CorruptError($"The backup entry '{name}' escapes the restore folder."));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var input = entry.Open();
            using var output = File.Create(destination);
            input.CopyTo(output);
        }

        return Result.Ok();
    }
}
