namespace CryBits.Networking.Abstractions;

/// <summary>
/// The outcome of one receive attempt.
/// </summary>
/// <param name="Success">Whether a payload was returned.</param>
/// <param name="Channel">The channel the payload was received on.</param>
/// <param name="Payload">The opaque payload bytes. Empty when <paramref name="Success"/> is false.</param>
/// <param name="Error">The failure, when <paramref name="Success"/> is false.</param>
/// <remarks>
/// Expected failures travel in <see cref="Error"/> rather than as exceptions, so a closed session is a
/// value the caller checks rather than an error path that can escape.
/// </remarks>
public readonly record struct TransportReceiveResult(
    bool Success,
    ChannelKind Channel,
    ReadOnlyMemory<byte> Payload,
    TransportError? Error
)
{
    /// <summary>Creates a successful receive result.</summary>
    /// <param name="channel">The channel the payload arrived on.</param>
    /// <param name="payload">The opaque payload bytes.</param>
    /// <returns>A result that carries <paramref name="payload"/>.</returns>
    public static TransportReceiveResult Ok(ChannelKind channel, ReadOnlyMemory<byte> payload) =>
        new(true, channel, payload, null);

    /// <summary>Creates a failed receive result.</summary>
    /// <param name="error">The failure reason.</param>
    /// <returns>A result that carries <paramref name="error"/> and no payload.</returns>
    public static TransportReceiveResult Fail(TransportError error) =>
        new(false, ChannelKind.Control, ReadOnlyMemory<byte>.Empty, error);
}
