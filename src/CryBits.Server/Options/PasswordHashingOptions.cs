namespace CryBits.Server.Options;

/// <summary>
/// Password-hashing cost and concurrency settings.
/// </summary>
/// <remarks>
/// The cost is configurable so an operator can raise it without a code change. Stored hashes carry their
/// own parameters, so a change rehashes on the next successful login instead of locking accounts out.
/// </remarks>
public sealed record PasswordHashingOptions
{
    /// <summary>Memory used by one derivation, in kibibytes.</summary>
    public int MemorySizeKb { get; init; } = 65_536;

    /// <summary>Number of passes.</summary>
    public int Iterations { get; init; } = 3;

    /// <summary>Number of lanes.</summary>
    public int Parallelism { get; init; } = 4;

    /// <summary>Derived key length in bytes.</summary>
    public int HashLength { get; init; } = 32;

    /// <summary>The maximum number of simultaneous derivations in this process.</summary>
    public int MaxConcurrentHashes { get; init; } = 4;
}
