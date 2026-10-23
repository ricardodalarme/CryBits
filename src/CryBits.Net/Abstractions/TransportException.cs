namespace CryBits.Net.Abstractions;

/// <summary>
/// The exception a transport throws when an expected failure cannot be returned as a value.
/// </summary>
/// <remarks>
/// <see cref="ISessionChannel.SendAsync"/> has no value result, so a channel policy that rejects a
/// payload, or a send that races a close, surfaces through this exception. Callers branch on
/// <see cref="TransportError.Code"/>; the message is for diagnostics only.
/// </remarks>
public sealed class TransportException : Exception
{
    /// <summary>Creates a transport exception carrying <paramref name="error"/>.</summary>
    /// <param name="error">The failure class and message.</param>
    public TransportException(TransportError error)
        : base(error.Message) => TransportErrorValue = error;

    /// <summary>Creates a transport exception carrying <paramref name="error"/> and a cause.</summary>
    /// <param name="error">The failure class and message.</param>
    /// <param name="innerException">The underlying failure.</param>
    public TransportException(TransportError error, Exception innerException)
        : base(error.Message, innerException) => TransportErrorValue = error;

    /// <summary>Creates a transport exception with an explicit message.</summary>
    /// <param name="message">The diagnostic message.</param>
    public TransportException(string message)
        : base(message) => TransportErrorValue = new TransportError(TransportErrorCode.Internal, message);

    /// <summary>Creates a transport exception with an explicit message and a cause.</summary>
    /// <param name="message">The diagnostic message.</param>
    /// <param name="innerException">The underlying failure.</param>
    public TransportException(string message, Exception innerException)
        : base(message, innerException) =>
        TransportErrorValue = new TransportError(TransportErrorCode.Internal, message);

    /// <summary>The failure class and message.</summary>
    public TransportError TransportErrorValue { get; }

    /// <summary>Creates the exception reported when work is attempted on a closed transport.</summary>
    /// <param name="reason">Why the session or listener closed.</param>
    /// <returns>An exception with <see cref="TransportErrorCode.Closed"/>.</returns>
    public static TransportException Closed(TransportCloseReason reason) =>
        new(new TransportError(TransportErrorCode.Closed, $"The transport is closed. Reason: {reason}."));

    /// <summary>Creates the exception reported when a bounded queue refuses a payload.</summary>
    /// <param name="channel">The saturated channel.</param>
    /// <param name="capacity">The queue capacity in messages.</param>
    /// <returns>An exception with <see cref="TransportErrorCode.Backpressure"/>.</returns>
    public static TransportException Backpressure(ChannelKind channel, int capacity) =>
        new(new TransportError(
            TransportErrorCode.Backpressure,
            $"The {channel} channel queue is full ({capacity} messages)."));
}
