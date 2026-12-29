using CryBits.Networking.Framing;

namespace CryBits.Server.Options;

/// <summary>
/// Tuning for command ingress.
/// </summary>
/// <remarks>
/// Every value is a bound, not a target: the defaults are sized for a thirty-hertz world where one
/// session sends a handful of commands per tick, and a client that exceeds them is throttled or closed
/// instead of being allowed to consume the tick.
/// </remarks>
public sealed record ServerIngressOptions
{
    /// <summary>The default number of commands drained per session per tick.</summary>
    public const int DefaultMaxCommandsPerSessionPerTick = 32;

    /// <summary>The default sustained command rate per session, in commands per second.</summary>
    public const int DefaultCommandsPerSecond = 120;

    /// <summary>The default burst a session may spend at once.</summary>
    public const int DefaultBurstCapacity = 60;

    /// <summary>The default number of consecutive saturated ticks that closes a session as overload.</summary>
    public const int DefaultMaxSaturatedTicks = 3;

    /// <summary>The number of commands drained for one session in one tick.</summary>
    public int MaxCommandsPerSessionPerTick { get; init; } = DefaultMaxCommandsPerSessionPerTick;

    /// <summary>The sustained command rate of one session.</summary>
    public int CommandsPerSecond { get; init; } = DefaultCommandsPerSecond;

    /// <summary>The largest burst a session may spend after an idle period.</summary>
    public int BurstCapacity { get; init; } = DefaultBurstCapacity;

    /// <summary>
    /// How many consecutive ticks a session must stay at its per-tick bound before it is closed as
    /// overloaded.
    /// </summary>
    /// <remarks>
    /// A single burst is legitimate input; a session that never lets the queue empty is not. The
    /// consecutive requirement keeps a busy moment from closing an honest peer.
    /// </remarks>
    public int MaxSaturatedTicks { get; init; } = DefaultMaxSaturatedTicks;

    /// <summary>The largest frame payload accepted from a client.</summary>
    public int MaxPayloadBytes { get; init; } = FrameCodec.MaxPayloadLength;

    /// <summary>Validates the option values.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxCommandsPerSessionPerTick);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(CommandsPerSecond);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BurstCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxSaturatedTicks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPayloadBytes);
    }
}
