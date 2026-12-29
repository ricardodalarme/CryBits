using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CryBits.Core.Results;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Reads and writes the outer backup package envelope and safe archive paths.
/// </summary>
/// <remarks>
/// The envelope is a small header followed by either the zip payload or a chunked AES-256-GCM stream of it.
/// Unencrypted packages are read directly through a seekable slice over the backing <see cref="FileStream"/>,
/// and encrypted packages stream-decrypt into a temporary file so large backups are never buffered whole in
/// memory. Every archive path is checked against traversal before it is extracted, because a backup file is
/// untrusted input once it has been copied or handed between machines.
/// </remarks>
internal static class BackupPackage
{
    private static readonly byte[] Magic = "CRYBKUP1"u8.ToArray();
    private const int HeaderLength = 9;
    private const byte FlagEncrypted = 0x01;
    private const int StreamBufferSize = 81_920;

    /// <summary>An opened backup package exposing a seekable ZIP stream until disposed.</summary>
    internal sealed class OpenedPackage : IDisposable
    {
        private readonly string? _temporaryFile;
        private bool _disposed;

        internal OpenedPackage(Stream zipStream, long packageBytes, bool encrypted, string? temporaryFile)
        {
            ZipStream = zipStream;
            PackageBytes = packageBytes;
            Encrypted = encrypted;
            _temporaryFile = temporaryFile;
        }

        /// <summary>The seekable ZIP stream positioned at the start of the archive.</summary>
        public Stream ZipStream { get; }

        /// <summary>The total size of the outer backup file on disk, in bytes.</summary>
        public long PackageBytes { get; }

        /// <summary>Whether the outer package was encrypted.</summary>
        public bool Encrypted { get; }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ZipStream.Dispose();
            if (_temporaryFile is not null)
            {
                BackupFiles.TryDelete(_temporaryFile);
            }
        }
    }

    /// <summary>Streams a zip file into a wrapped backup package, encrypting it when a password is given.</summary>
    /// <param name="zipPath">The source zip file.</param>
    /// <param name="outputPath">The destination package file.</param>
    /// <param name="password">The password, or <see langword="null"/> for a plain package.</param>
    /// <param name="cancellationToken">Cancels the I/O.</param>
    public static async Task WrapFileAsync(
        string zipPath,
        string outputPath,
        string? password,
        CancellationToken cancellationToken = default
    )
    {
        var encrypted = !string.IsNullOrEmpty(password);
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        header[Magic.Length] = encrypted ? FlagEncrypted : (byte)0;

        await using var input = new FileStream(
            zipPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            StreamBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan
        );
        await using var output = new FileStream(
            outputPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            StreamBufferSize,
            FileOptions.Asynchronous
        );
        await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        if (encrypted)
        {
            await BackupCrypto.EncryptStreamAsync(input, output, password!, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await input.CopyToAsync(output, StreamBufferSize, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Opens a backup package for streaming read without loading the entire file into memory.</summary>
    /// <param name="backupPath">The package file path.</param>
    /// <param name="password">The supplied password, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the I/O.</param>
    /// <returns>An opened package whose <see cref="OpenedPackage.ZipStream"/> is seekable, or a stable failure.</returns>
    public static async Task<Result<OpenedPackage>> OpenAsync(
        string backupPath,
        string? password,
        CancellationToken cancellationToken = default
    )
    {
        var fileStream = new FileStream(
            backupPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            StreamBufferSize,
            FileOptions.Asynchronous
        );
        try
        {
            var packageBytes = fileStream.Length;
            var header = new byte[HeaderLength];
            var read = 0;
            while (read < HeaderLength)
            {
                var n = await fileStream.ReadAsync(header.AsMemory(read), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            if (read < HeaderLength || !header.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            {
                await fileStream.DisposeAsync().ConfigureAwait(false);
                return Result<OpenedPackage>.Fail(
                    BackupErrors.InvalidFormatError("The file is not a CryBits backup package.")
                );
            }

            var flags = header[Magic.Length];
            if ((flags & ~FlagEncrypted) != 0)
            {
                await fileStream.DisposeAsync().ConfigureAwait(false);
                return Result<OpenedPackage>.Fail(
                    BackupErrors.InvalidFormatError("The backup package uses unknown flags.")
                );
            }

            var encrypted = (flags & FlagEncrypted) != 0;
            if (!encrypted)
            {
                var slice = new SubStream(fileStream, HeaderLength);
                return Result<OpenedPackage>.Ok(new OpenedPackage(slice, packageBytes, false, temporaryFile: null));
            }

            if (string.IsNullOrEmpty(password))
            {
                await fileStream.DisposeAsync().ConfigureAwait(false);
                return Result<OpenedPackage>.Fail(
                    BackupErrors.WrongPasswordError("This backup is password protected; supply the password.")
                );
            }

            var tempPath = Path.Combine(Path.GetTempPath(), $"crybits-backup-open-{Guid.CreateVersion7():N}.zip");
            FileStream? decryptedStream = null;
            try
            {
                var tempOptions = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                    BufferSize = StreamBufferSize,
                    Options = FileOptions.Asynchronous,
                };
                if (!OperatingSystem.IsWindows())
                {
                    tempOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                }

                decryptedStream = new FileStream(tempPath, tempOptions);
                var decrypted = await BackupCrypto
                    .DecryptStreamAsync(fileStream, decryptedStream, password, cancellationToken)
                    .ConfigureAwait(false);
                await fileStream.DisposeAsync().ConfigureAwait(false);
                if (decrypted.IsFailure)
                {
                    await decryptedStream.DisposeAsync().ConfigureAwait(false);
                    BackupFiles.TryDelete(tempPath);
                    return Result<OpenedPackage>.Fail(decrypted.Error);
                }

                decryptedStream.Position = 0;
                return Result<OpenedPackage>.Ok(new OpenedPackage(decryptedStream, packageBytes, true, tempPath));
            }
            catch
            {
                if (decryptedStream is not null)
                {
                    await decryptedStream.DisposeAsync().ConfigureAwait(false);
                }

                BackupFiles.TryDelete(tempPath);
                throw;
            }
        }
        catch
        {
            await fileStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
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

    /// <summary>Read-only seekable slice over a backing stream starting at a fixed header offset.</summary>
    private sealed class SubStream(Stream inner, long offset) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => inner.Length - offset;

        public override long Position
        {
            get => inner.Position - offset;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                inner.Position = offset + value;
            }
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int index, int count) => inner.Read(buffer, index, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long delta, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset + delta,
                SeekOrigin.Current => inner.Position + delta,
                SeekOrigin.End => inner.Length + delta,
                _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, null),
            };
            if (target < offset)
            {
                throw new IOException("An attempt was made to move the position before the beginning of the archive.");
            }

            return inner.Seek(target, SeekOrigin.Begin) - offset;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int index, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
