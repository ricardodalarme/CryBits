using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CryBits.Client.Login;

/// <summary>The explicit client trust mode for one login endpoint.</summary>
public enum LoginTrustMode
{
    /// <summary>Validate the certificate chain, hostname and fail-closed revocation against the OS store.</summary>
    Ca = 1,

    /// <summary>Compare the leaf DER SHA-256 against the owner-entered fingerprint for this endpoint.</summary>
    Pinned = 2,
}

/// <summary>The presented identity a player must confirm out of band.</summary>
/// <param name="Endpoint">The canonical <c>host:port</c>.</param>
/// <param name="Fingerprint">The 64 lower-case hex SHA-256 leaf fingerprint.</param>
public sealed record LoginPinRequest(string Endpoint, string Fingerprint);

/// <summary>One stored trust record for a canonical <c>host:loginport</c>.</summary>
/// <param name="Mode">The trusted mode.</param>
/// <param name="Pin">The 64 lower-case hex fingerprint when the mode is Pinned, or null.</param>
public sealed record LoginTrustRecord(LoginTrustMode Mode, string? Pin);

/// <summary>Canonical endpoint keys and the owner-only pin/trust file.</summary>
/// <remarks>
/// The record key is the canonical <c>host:loginport</c>: trimmed, lower-cased, no trailing dot, IPv6
/// literal in brackets, decimal port. A record never applies to another host or port. A missing or
/// malformed file fails closed, and writes are atomic and owner-only.
/// </remarks>
public sealed class LoginTrustStore
{
    private readonly string? _path;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, LoginTrustRecord> _records = [with(StringComparer.Ordinal)];

    /// <summary>Opens a trust store from <paramref name="path"/>, or an empty in-memory store when blank.</summary>
    /// <param name="path">The owner-only file path, or blank/empty for in-memory only.</param>
    public LoginTrustStore(string? path = null)
    {
        _path = string.IsNullOrWhiteSpace(path) ? null : path;
        if (_path is not null && File.Exists(_path))
        {
            Load(_path);
        }
    }

    /// <summary>Canonicalizes the endpoint key <c>host:loginport</c>.</summary>
    /// <param name="host">The host name or IP literal.</param>
    /// <param name="port">The login port.</param>
    /// <returns>The canonical key.</returns>
    public static string CanonicalEndpointKey(string host, int port)
    {
        var trimmed = (host ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant();
        if (trimmed.StartsWith('[', StringComparison.Ordinal) && trimmed.EndsWith(']', StringComparison.Ordinal))
        {
            trimmed = trimmed[1..^1];
        }

        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            trimmed = "[" + trimmed + "]";
        }

        return trimmed + ":" + port.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Reads the record for an endpoint key.</summary>
    /// <param name="endpointKey">The canonical key.</param>
    /// <param name="record">The record when present.</param>
    /// <returns><see langword="true"/> when a record exists.</returns>
    public bool TryGet(string endpointKey, out LoginTrustRecord record)
    {
        lock (_gate)
        {
            return _records.TryGetValue(endpointKey, out record!);
        }
    }

    /// <summary>Atomically stores a trust record for the exact endpoint key.</summary>
    /// <param name="endpointKey">The canonical key.</param>
    /// <param name="record">The record to store.</param>
    public void Store(string endpointKey, LoginTrustRecord record)
    {
        ArgumentException.ThrowIfNullOrEmpty(endpointKey);
        ArgumentNullException.ThrowIfNull(record);
        ValidateRecord(record, "The trust record to store");

        lock (_gate)
        {
            _records[endpointKey] = record;
            if (_path is not null)
            {
                Persist();
            }
        }
    }

    /// <summary>Removes a trust record explicitly.</summary>
    /// <param name="endpointKey">The canonical key.</param>
    public void Remove(string endpointKey)
    {
        lock (_gate)
        {
            if (_records.Remove(endpointKey) && _path is not null)
            {
                Persist();
            }
        }
    }

    /// <summary>Validates a 64 lower-case hex fingerprint.</summary>
    /// <param name="pin">The candidate.</param>
    /// <returns><see langword="true"/> for exactly 64 lower-case hex digits.</returns>
    public static bool IsValidPin(string? pin)
    {
        if (pin is not { Length: 64 })
        {
            return false;
        }

        foreach (var character in pin)
        {
            if (character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Normalizes an entered fingerprint to lower case, rejecting anything but 64 hex digits.</summary>
    /// <param name="pin">The owner-entered value.</param>
    /// <returns>
    /// The 64 lower-case hex digits, or <see langword="null"/> when the text is not exactly 64 hex digits.
    /// </returns>
    public static string? NormalizeEnteredPin(string? pin)
    {
        if (string.IsNullOrWhiteSpace(pin))
        {
            return null;
        }

        var compact = new string([.. pin.Where(static character => character != ':' && !char.IsWhiteSpace(character))]);
        if (compact.Length != 64)
        {
            return null;
        }

        foreach (var character in compact)
        {
            if (!Uri.IsHexDigit(character))
            {
                return null;
            }
        }

        return compact.ToLowerInvariant();
    }

    /// <summary>Compares a presented DER certificate with an expected fingerprint in constant time.</summary>
    /// <param name="certificateDer">The leaf DER bytes.</param>
    /// <param name="expectedPin">The 64 lower-case hex fingerprint.</param>
    /// <returns><see langword="true"/> when the SHA-256 digest matches byte-for-byte.</returns>
    public static bool FingerprintMatches(ReadOnlySpan<byte> certificateDer, string? expectedPin)
    {
        if (!IsValidPin(expectedPin))
        {
            return false;
        }

        var expected = Convert.FromHexString(expectedPin!);
        Span<byte> actual = stackalloc byte[32];
        SHA256.HashData(certificateDer, actual);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static void ValidateRecord(LoginTrustRecord record, string description)
    {
        if (record.Mode == LoginTrustMode.Ca)
        {
            if (record.Pin is not null)
            {
                throw new InvalidOperationException(description + " must not carry a pin in Ca mode.");
            }

            return;
        }

        if (record.Mode != LoginTrustMode.Pinned || !IsValidPin(record.Pin))
        {
            throw new InvalidOperationException(description + " needs a 64 lower-case hex pin in Pinned mode.");
        }
    }

    private void Load(string path)
    {
        foreach (var rawLine in File.ReadAllLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#', StringComparison.Ordinal))
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3)
            {
                throw new InvalidOperationException("The login trust store is malformed; refusing to trust it.");
            }

            if (parts[1] == "Ca")
            {
                _records[parts[0]] = new LoginTrustRecord(LoginTrustMode.Ca, null);
            }
            else if (parts[1] == "Pinned" && IsValidPin(parts[2]))
            {
                _records[parts[0]] = new LoginTrustRecord(LoginTrustMode.Pinned, parts[2]);
            }
            else
            {
                throw new InvalidOperationException(
                    "The login trust store contains an invalid record; refusing to trust it."
                );
            }
        }
    }

    private void Persist()
    {
        var target = _path!;
        var directory = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(directory);
            }
            else
            {
                Directory.CreateDirectory(
                    directory,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                );
            }
        }

        var builder = new StringBuilder();
        foreach (var pair in _records.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            builder
                .Append(pair.Key)
                .Append(' ')
                .Append(pair.Value.Mode.ToString())
                .Append(' ')
                .Append(pair.Value.Mode == LoginTrustMode.Pinned ? pair.Value.Pin : "-")
                .Append('\n');
        }

        var temporary = target + ".tmp-" + Path.GetRandomFileName();
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temporary, options))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(builder.ToString());
                writer.Flush();
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
