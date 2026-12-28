using System.Globalization;

namespace CryBits.Core.Time;

/// <summary>
/// The fixed simulation frequency, expressed in ticks per second.
/// </summary>
/// <remarks>
/// Simulation math uses only <see cref="Hertz"/>, <see cref="TicksPerSecond"/>, <see cref="Add"/>,
/// and <see cref="TicksFor"/>. <see cref="TickDuration"/> exists for schedulers and presentation
/// and is not authoritative simulation state. A <see langword="default"/> instance is invalid;
/// use the constructor.
/// </remarks>
public readonly record struct TickRate
{
    /// <summary>
    /// The rate a server runs at unless told otherwise, and the one that durations written in ticks assume.
    /// </summary>
    public const int DefaultHertz = 30;

    /// <summary>The <see cref="DefaultHertz"/> rate.</summary>
    public static TickRate Default => new(DefaultHertz);

    /// <summary>The lowest supported tick rate.</summary>
    public const int MinHertz = 1;

    /// <summary>The highest supported tick rate.</summary>
    public const int MaxHertz = 1000;

    /// <summary>Creates a tick rate.</summary>
    /// <param name="hertz">The number of ticks per second, from <see cref="MinHertz"/> to <see cref="MaxHertz"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="hertz"/> is outside the supported range.</exception>
    public TickRate(int hertz)
    {
        if (hertz is < MinHertz or > MaxHertz)
        {
            throw new ArgumentOutOfRangeException(
                nameof(hertz),
                hertz,
                $"The tick rate must be between {MinHertz} and {MaxHertz} hertz."
            );
        }

        Hertz = hertz;
    }

    /// <summary>Gets the number of ticks per second.</summary>
    public int Hertz { get; }

    /// <summary>Gets the number of ticks in one second.</summary>
    public int TicksPerSecond => Hertz;

    /// <summary>Gets the nominal duration of one tick, truncated to whole <see cref="TimeSpan"/> ticks.</summary>
    /// <exception cref="InvalidOperationException">This value is a <see langword="default"/> instance.</exception>
    public TimeSpan TickDuration
    {
        get
        {
            EnsureInitialized();
            return TimeSpan.FromTicks(TimeSpan.TicksPerSecond / Hertz);
        }
    }

    /// <summary>Advances a tick by a whole number of ticks.</summary>
    /// <param name="tick">The tick to advance.</param>
    /// <param name="count">The number of ticks to add. May be negative.</param>
    /// <returns>The advanced tick.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="long"/> range.</exception>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public Tick Add(Tick tick, long count) => new(checked(tick.Value + count));

    /// <summary>Converts a duration to a whole number of ticks, rounding down.</summary>
    /// <param name="duration">The duration to convert. Must not be negative.</param>
    /// <returns>The number of whole ticks contained in <paramref name="duration"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">This value is a <see langword="default"/> instance.</exception>
    public long TicksFor(TimeSpan duration)
    {
        EnsureInitialized();

        if (duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration must not be negative.");
        }

        var seconds = duration.Ticks / TimeSpan.TicksPerSecond;
        var remainder = duration.Ticks % TimeSpan.TicksPerSecond;
        return (seconds * Hertz) + (remainder * Hertz / TimeSpan.TicksPerSecond);
    }
#pragma warning restore CA1822

    /// <inheritdoc />
    /// <remarks>The text is formatted with the invariant culture.</remarks>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Hertz}Hz");

    private void EnsureInitialized()
    {
        if (Hertz < MinHertz)
        {
            throw new InvalidOperationException(
                "The tick rate is not initialized; construct it with a positive hertz value."
            );
        }
    }
}
