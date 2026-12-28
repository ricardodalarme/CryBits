namespace CryBits.Networking.Security;

/// <summary>
/// Limits applied to one encrypted session's send and receive state.
/// </summary>
/// <remarks>
/// The defaults are the protocol's bounds: 2^32 frames and 1 TiB per direction per key, 24 hours of key
/// age, and 16 authentication failures in 10 seconds. Tests may lower them to exercise the exact
/// boundaries without sending billions of frames.
/// </remarks>
public sealed record SecureChannelOptions
{
    /// <summary>The default frame limit per direction per key (2^32).</summary>
    public const long DefaultFrameLimit = 1L << 32;

    /// <summary>The default byte limit per direction per key (2^40, 1 TiB).</summary>
    public const long DefaultByteLimit = 1L << 40;

    /// <summary>The default session key age limit.</summary>
    public static readonly TimeSpan DefaultKeyAgeLimit = TimeSpan.FromHours(24);

    /// <summary>The default authentication failure count that closes a session.</summary>
    public const int DefaultMaxAuthenticationFailures = 16;

    /// <summary>The default window in which authentication failures count.</summary>
    public static readonly TimeSpan DefaultAuthenticationFailureWindow = TimeSpan.FromSeconds(10);

    /// <summary>The frame limit per direction per key.</summary>
    public long FrameLimit { get; init; } = DefaultFrameLimit;

    /// <summary>The byte limit per direction per key.</summary>
    public long ByteLimit { get; init; } = DefaultByteLimit;

    /// <summary>The maximum key age from the monotonic session start.</summary>
    public TimeSpan KeyAgeLimit { get; init; } = DefaultKeyAgeLimit;

    /// <summary>The authentication failures that close the session.</summary>
    public int MaxAuthenticationFailures { get; init; } = DefaultMaxAuthenticationFailures;

    /// <summary>The window in which authentication failures count.</summary>
    public TimeSpan AuthenticationFailureWindow { get; init; } = DefaultAuthenticationFailureWindow;

    /// <summary>
    /// The monotonic clock in milliseconds used for key age and failure windows, or <see langword="null"/>
    /// for the framework monotonic timestamp.
    /// </summary>
    public Func<long>? MonotonicMilliseconds { get; init; }

    /// <summary>The monotonic start value, or <see langword="null"/> to read it from the clock at creation.</summary>
    public long? StartMonotonicMilliseconds { get; init; }

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(FrameLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ByteLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxAuthenticationFailures);
        if (KeyAgeLimit <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(KeyAgeLimit),
                KeyAgeLimit,
                "The key age limit must be positive."
            );
        }

        if (AuthenticationFailureWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AuthenticationFailureWindow),
                AuthenticationFailureWindow,
                "The failure window must be positive."
            );
        }
    }
}
