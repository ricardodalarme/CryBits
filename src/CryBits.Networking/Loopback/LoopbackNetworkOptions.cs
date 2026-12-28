using CryBits.Networking.Abstractions;
using CryBits.Networking.Channels;

namespace CryBits.Networking.Loopback;

/// <summary>
/// The deterministic conditions a <see cref="LoopbackNetwork"/> simulates.
/// </summary>
/// <remarks>
/// <para>
/// Every probability is expressed in permille (parts per thousand) so the fault model stays integer-only.
/// Latency and jitter are virtual time: they never read a clock, they only order packets inside a
/// <see cref="LoopbackNetwork.Pump"/>.
/// </para>
/// <para>
/// Each channel has its own queue settings, which is what keeps a saturated bulk stream from stalling
/// control traffic.
/// </para>
/// </remarks>
public sealed record LoopbackNetworkOptions
{
    /// <summary>The default conditions: no faults, zero latency, 1024-byte MTU, 32-message channels.</summary>
    public static LoopbackNetworkOptions Default { get; } = new();

    /// <summary>The one-way base delay applied to every packet.</summary>
    public TimeSpan Latency { get; init; } = TimeSpan.Zero;

    /// <summary>The upper bound of the uniform jitter added to <see cref="Latency"/>.</summary>
    /// <remarks>
    /// Jitter is applied with whole-millisecond granularity: a value below one millisecond behaves as
    /// zero, and the fractional part of any larger value is truncated. The upper bound is
    /// <c>int.MaxValue - 1</c> milliseconds so the per-packet draw stays inside a 32-bit range.
    /// </remarks>
    public TimeSpan Jitter { get; init; } = TimeSpan.Zero;

    /// <summary>How often a packet is lost, in permille.</summary>
    public int LossPermille { get; init; }

    /// <summary>How often a packet is transmitted twice, in permille.</summary>
    public int DuplicationPermille { get; init; }

    /// <summary>How often a packet receives an extra reordering delay, in permille.</summary>
    public int ReorderPermille { get; init; }

    /// <summary>The base extra delay applied to a reordered packet. The actual delay is one to four times this value.</summary>
    public TimeSpan ReorderDelay { get; init; } = TimeSpan.Zero;

    /// <summary>The largest packet the simulated link carries. Larger payloads are fragmented.</summary>
    public int MaxTransmissionUnit { get; init; } = 1024;

    /// <summary>
    /// How many times a reliable payload is transmitted before the transport gives up on it. Giving up
    /// closes the session with <see cref="TransportCloseReason.Timeout"/>, because a reliable stream that
    /// cannot deliver is a broken connection rather than a stalled queue.
    /// </summary>
    public int MaxTransmissionAttempts { get; init; } = 8;

    /// <summary>The seed for the fault injection stream.</summary>
    public ulong FaultSeed { get; init; }

    /// <summary>Whether the network records a <see cref="Diagnostics.TransportTrace"/>.</summary>
    public bool RecordTrace { get; init; } = true;

    /// <summary>The queue settings for <see cref="ChannelKind.Control"/>.</summary>
    public ChannelQueueOptions Control { get; init; } = ChannelQueueOptions.Default;

    /// <summary>The queue settings for <see cref="ChannelKind.Commands"/>.</summary>
    public ChannelQueueOptions Commands { get; init; } = ChannelQueueOptions.Default;

    /// <summary>The queue settings for <see cref="ChannelKind.Bulk"/>.</summary>
    public ChannelQueueOptions Bulk { get; init; } = ChannelQueueOptions.Default;

    /// <summary>The queue settings for <see cref="ChannelKind.Snapshots"/>.</summary>
    public ChannelQueueOptions Snapshots { get; init; } = ChannelQueueOptions.Default;

    /// <summary>The queue settings for <see cref="ChannelKind.Movement"/>.</summary>
    public ChannelQueueOptions Movement { get; init; } = ChannelQueueOptions.Default;

    /// <summary>Returns the queue settings configured for <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel to look up.</param>
    /// <returns>The channel's bounded queue settings.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="channel"/> is not a defined channel.</exception>
    public ChannelQueueOptions For(ChannelKind channel) =>
        channel switch
        {
            ChannelKind.Control => Control,
            ChannelKind.Commands => Commands,
            ChannelKind.Bulk => Bulk,
            ChannelKind.Snapshots => Snapshots,
            ChannelKind.Movement => Movement,
            _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "The channel is not defined."),
        };

    /// <summary>Validates every setting, throwing on a value the transport cannot honor.</summary>
    /// <exception cref="ArgumentOutOfRangeException">One of the settings is out of range.</exception>
    internal void Validate()
    {
        if (Latency < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(Latency), Latency, "Latency must not be negative.");
        }

        if (Jitter < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(Jitter), Jitter, "Jitter must not be negative.");
        }

        if (Jitter.Ticks / TimeSpan.TicksPerMillisecond > int.MaxValue - 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Jitter),
                Jitter,
                "Jitter must not exceed int.MaxValue - 1 whole milliseconds."
            );
        }

        if (ReorderDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReorderDelay),
                ReorderDelay,
                "Reorder delay must not be negative."
            );
        }

        if (ReorderPermille > 0 && ReorderDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReorderDelay),
                ReorderDelay,
                "A non-zero reorder probability requires a positive reorder delay."
            );
        }

        if (MaxTransmissionUnit <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxTransmissionUnit),
                MaxTransmissionUnit,
                "The maximum transmission unit must be positive."
            );
        }

        if (MaxTransmissionAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxTransmissionAttempts),
                MaxTransmissionAttempts,
                "A reliable packet must be attempted at least once."
            );
        }

        ValidatePermille(LossPermille, nameof(LossPermille));
        ValidatePermille(DuplicationPermille, nameof(DuplicationPermille));
        ValidatePermille(ReorderPermille, nameof(ReorderPermille));

        foreach (
            var channel in (ReadOnlySpan<ChannelKind>)
                [
                    ChannelKind.Control,
                    ChannelKind.Commands,
                    ChannelKind.Bulk,
                    ChannelKind.Snapshots,
                    ChannelKind.Movement,
                ]
        )
        {
            var options = For(channel);
            if (options.Capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    channel.ToString(),
                    options.Capacity,
                    "A channel queue capacity must be positive."
                );
            }
        }
    }

    private static void ValidatePermille(int value, string name)
    {
        if (value is < 0 or > 1000)
        {
            throw new ArgumentOutOfRangeException(name, value, "A permille setting must be between 0 and 1000.");
        }
    }
}
