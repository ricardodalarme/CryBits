using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace CryBits.Server.Accounts.Login;

/// <summary>
/// Argon2id cost parameters.
/// </summary>
/// <remarks>
/// The defaults follow the OWASP recommendation for interactive logins. Stored hashes carry their own
/// parameters, so raising these values does not invalidate existing passwords: a successful login
/// rehashes the account in place.
/// </remarks>
/// <param name="MemorySizeKb">Memory used by one hash, in kibibytes.</param>
/// <param name="Iterations">Number of passes.</param>
/// <param name="Parallelism">Number of lanes.</param>
/// <param name="HashLength">Derived key length in bytes.</param>
/// <param name="MaxConcurrentHashes">The maximum number of simultaneous derivations in this process.</param>
public readonly record struct Argon2Parameters(
    int MemorySizeKb = 65_536,
    int Iterations = 3,
    int Parallelism = 4,
    int HashLength = 32,
    int MaxConcurrentHashes = 4
)
{
    /// <summary>The minimum accepted salt length, in bytes.</summary>
    public const int MinSaltLength = 16;

    /// <summary>The largest memory cost a stored PHC string may request, in kibibytes (256 MiB).</summary>
    public const int MaxDecodedMemorySizeKb = 262_144;

    /// <summary>The largest iteration count a stored PHC string may request.</summary>
    public const int MaxDecodedIterations = 64;

    /// <summary>The largest parallelism a stored PHC string may request.</summary>
    public const int MaxDecodedParallelism = 64;

    /// <summary>The production defaults.</summary>
    public static Argon2Parameters Default => new(65_536, 3, 4, 32);

    /// <summary>Validates the parameters before they are used.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside the supported range.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MemorySizeKb, 8);
        ArgumentOutOfRangeException.ThrowIfLessThan(Iterations, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Parallelism, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(HashLength, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(HashLength, 512);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxConcurrentHashes, 1);

        // Configured costs share the decode caps: a hash this build writes must be verifiable by this
        // build, and a stored hash above the cap is rejected rather than allowed to exhaust memory.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MemorySizeKb, MaxDecodedMemorySizeKb);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Iterations, MaxDecodedIterations);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Parallelism, MaxDecodedParallelism);
    }
}

/// <summary>
/// The result of verifying a password hash.
/// </summary>
/// <param name="Succeeded">Whether the password matched.</param>
/// <param name="NeedsRehash">Whether the stored hash uses outdated parameters or scheme.</param>
public readonly record struct PasswordVerificationResult(bool Succeeded, bool NeedsRehash)
{
    /// <summary>A failed verification.</summary>
    public static PasswordVerificationResult Failed => new(false, false);

    /// <summary>A successful verification with a current hash.</summary>
    public static PasswordVerificationResult Success => new(true, false);

    /// <summary>A successful verification of an outdated hash.</summary>
    public static PasswordVerificationResult SuccessNeedsRehash => new(true, true);
}

/// <summary>
/// A password hasher used by the authentication boundary.
/// </summary>
/// <remarks>
/// Hashes are self-describing and verified without a lookup of the account's old parameters. A malformed
/// or unsupported hash always verifies as a failure, never as an exception.
/// </remarks>
public interface IPasswordHasher
{
    /// <summary>The stable scheme name stored with an account.</summary>
    string Scheme { get; }

    /// <summary>Hashes a password with the current parameters.</summary>
    /// <param name="password">The password to hash.</param>
    /// <param name="cancellationToken">Cancels the wait for a free derivation slot.</param>
    /// <returns>A self-describing hash.</returns>
    Task<string> HashAsync(string password, CancellationToken cancellationToken = default);

    /// <summary>Verifies a password against a stored hash.</summary>
    /// <param name="encodedHash">The stored self-describing hash.</param>
    /// <param name="password">The candidate password.</param>
    /// <param name="cancellationToken">Cancels the wait for a free derivation slot.</param>
    /// <returns>The verdict and whether the stored hash should be replaced.</returns>
    Task<PasswordVerificationResult> VerifyAsync(
        string encodedHash,
        string password,
        CancellationToken cancellationToken = default
    );

    /// <summary>Performs a derivation with no observable outcome.</summary>
    /// <param name="password">The candidate password.</param>
    /// <param name="cancellationToken">Cancels the wait for a free derivation slot.</param>
    /// <remarks>
    /// An unknown account performs this work so a failed lookup costs the same as a wrong password, and
    /// account existence is not distinguishable by timing.
    /// </remarks>
    Task VerifyDummyAsync(string password, CancellationToken cancellationToken = default);
}

/// <summary>
/// Argon2id password hashing with PHC-encoded hashes and rehash-on-login support.
/// </summary>
/// <remarks>
/// The salt is generated with <see cref="RandomNumberGenerator"/> and the comparison is constant-time.
/// This type is only used at the authentication boundary, never in the simulation.
/// </remarks>
public sealed class Argon2IdPasswordHasher : IPasswordHasher, IDisposable
{
    /// <summary>The stable scheme name.</summary>
    public const string SchemeName = "argon2id";

    private const string VersionLabel = "v=19";

    private readonly Argon2Parameters _parameters;
    private readonly SemaphoreSlim _concurrency;

    /// <summary>Creates the hasher.</summary>
    /// <param name="parameters">The cost parameters, or <see langword="null"/> for the defaults.</param>
    public Argon2IdPasswordHasher(Argon2Parameters? parameters = null)
    {
        _parameters = parameters ?? Argon2Parameters.Default;
        _parameters.Validate();
        _concurrency = new SemaphoreSlim(_parameters.MaxConcurrentHashes, _parameters.MaxConcurrentHashes);
    }

    /// <inheritdoc />
    public void Dispose() => _concurrency.Dispose();

    /// <inheritdoc />
    public string Scheme => SchemeName;

    /// <inheritdoc />
    public async Task<string> HashAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var salt = new byte[Argon2Parameters.MinSaltLength];
        RandomNumberGenerator.Fill(salt);
        var hash = await DeriveBoundedAsync(password, salt, _parameters, cancellationToken).ConfigureAwait(false);
        return Encode(_parameters, salt, hash);
    }

    /// <inheritdoc />
    public async Task<PasswordVerificationResult> VerifyAsync(
        string encodedHash,
        string password,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(encodedHash) || string.IsNullOrEmpty(password))
        {
            return PasswordVerificationResult.Failed;
        }

        if (!TryDecode(encodedHash, out var stored, out var salt, out var hash))
        {
            return PasswordVerificationResult.Failed;
        }

        byte[] candidate;
        try
        {
            candidate = await DeriveBoundedAsync(password, salt, stored, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return PasswordVerificationResult.Failed;
        }

        if (!CryptographicOperations.FixedTimeEquals(candidate, hash))
        {
            return PasswordVerificationResult.Failed;
        }

        var outdated =
            stored.MemorySizeKb != _parameters.MemorySizeKb
            || stored.Iterations != _parameters.Iterations
            || stored.Parallelism != _parameters.Parallelism
            || stored.HashLength != _parameters.HashLength;

        return outdated ? PasswordVerificationResult.SuccessNeedsRehash : PasswordVerificationResult.Success;
    }

    /// <inheritdoc />
    public async Task VerifyDummyAsync(string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(password))
        {
            return;
        }

        var salt = new byte[Argon2Parameters.MinSaltLength];
        RandomNumberGenerator.Fill(salt);
        _ = await DeriveBoundedAsync(password, salt, _parameters, cancellationToken).ConfigureAwait(false);
    }

    private async Task<byte[]> DeriveBoundedAsync(
        string password,
        byte[] salt,
        Argon2Parameters parameters,
        CancellationToken cancellationToken
    )
    {
        await _concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            parameters.Validate();
            using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
            {
                Salt = salt,
                DegreeOfParallelism = parameters.Parallelism,
                MemorySize = parameters.MemorySizeKb,
                Iterations = parameters.Iterations,
            };

            // GetBytes would block this thread until the lanes finish.
            return await argon2.GetBytesAsync(parameters.HashLength).ConfigureAwait(false);
        }
        finally
        {
            _concurrency.Release();
        }
    }

    private static string Encode(Argon2Parameters parameters, byte[] salt, byte[] hash) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"${SchemeName}$v=19$m={parameters.MemorySizeKb},t={parameters.Iterations},p={parameters.Parallelism}${ToBase64(salt)}${ToBase64(hash)}"
        );

    private static bool TryDecode(string encoded, out Argon2Parameters parameters, out byte[] salt, out byte[] hash)
    {
        parameters = default;
        salt = [];
        hash = [];

        var parts = encoded.Split('$');
        if (parts.Length != 6 || parts[0].Length != 0 || parts[1] != SchemeName || parts[2] != VersionLabel)
        {
            return false;
        }

        var cost = parts[3].Split(',');
        if (
            cost.Length != 3
            || !TryParseCost(cost[0], "m=", out var memory)
            || !TryParseCost(cost[1], "t=", out var iterations)
            || !TryParseCost(cost[2], "p=", out var parallelism)
        )
        {
            return false;
        }

        try
        {
            salt = FromBase64(parts[4]);
            hash = FromBase64(parts[5]);
        }
        catch (FormatException)
        {
            return false;
        }

        parameters = new Argon2Parameters(memory, iterations, parallelism, hash.Length);
        return salt.Length >= Argon2Parameters.MinSaltLength
            && hash.Length >= 16
            && memory >= 8
            && memory <= Argon2Parameters.MaxDecodedMemorySizeKb
            && iterations >= 1
            && iterations <= Argon2Parameters.MaxDecodedIterations
            && parallelism >= 1
            && parallelism <= Argon2Parameters.MaxDecodedParallelism;
    }

    private static bool TryParseCost(string value, string prefix, out int parsed)
    {
        parsed = 0;
        return value.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(value.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out parsed);
    }

    private static string ToBase64(byte[] value) => Convert.ToBase64String(value).TrimEnd('=');

    private static byte[] FromBase64(string value)
    {
        var padding = (4 - (value.Length % 4)) % 4;
        return Convert.FromBase64String(value.PadRight(value.Length + padding, '='));
    }
}
