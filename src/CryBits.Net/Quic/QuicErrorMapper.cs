// System.Net.Quic is annotated with OS platform support even though the transport probes
// QuicListener.IsSupported/QuicConnection.IsSupported at runtime. The guard runs before any call.
#pragma warning disable CA1416

using CryBits.Net.Abstractions;
using System.Net.Quic;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace CryBits.Net.Quic;

/// <summary>
/// Translates platform QUIC failures into the transport contract's error and close vocabularies.
/// </summary>
/// <remarks>
/// <para>
/// Messages are deliberately generic. A MsQuic error can carry a peer host name or a certificate
/// subject, and none of that belongs in a transport error that may be logged. The original exception is
/// retained as the inner exception for a debugger.
/// </para>
/// <para>
/// The transport never decodes a protocol rejection, so a peer <c>ProtocolRejection.Detail</c> is never
/// copied into a message, exception, or log line. Callers that later decode one must apply W5-C2's
/// no-verbatim-logging rule themselves.
/// </para>
/// <para>
/// The type is public so tests and composition roots can assert the mapping without the product
/// assembly granting <c>InternalsVisibleTo</c>, which the architecture forbids.
/// </para>
/// </remarks>
public static class QuicErrorMapper
{
    /// <summary>The application close code that reports an orderly close.</summary>
    public const long NormalCloseCode = 0;

    /// <summary>The application close code that reports a draining server.</summary>
    public const long ServerShutdownCloseCode = 1;

    /// <summary>The application close code that reports a peer protocol violation.</summary>
    public const long ProtocolErrorCloseCode = 2;

    /// <summary>The application close code that reports an expired deadline.</summary>
    public const long TimeoutCloseCode = 3;

    /// <summary>The application close code that reports a broken network path.</summary>
    public const long NetworkErrorCloseCode = 4;

    /// <summary>Maps an arbitrary transport failure to a structured error and close reason.</summary>
    /// <param name="exception">The failure observed by a stream, connection, or handshake.</param>
    /// <returns>The transport error and the reason the session should record.</returns>
    public static QuicFailure Map(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            QuicException quic => MapQuic(quic),
            AuthenticationException auth => new QuicFailure(
                new TransportError(TransportErrorCode.Unsupported, "The TLS handshake was rejected."),
                TransportCloseReason.ProtocolError,
                auth),
            CryptographicException crypto => new QuicFailure(
                new TransportError(TransportErrorCode.Unsupported, "The certificate could not be validated."),
                TransportCloseReason.ProtocolError,
                crypto),
            EndOfStreamException stream => new QuicFailure(
                new TransportError(TransportErrorCode.Malformed, "The peer ended a stream in the middle of a frame."),
                TransportCloseReason.ProtocolError,
                stream),
            ChannelClosedException closed => new QuicFailure(
                new TransportError(TransportErrorCode.Closed, "The transport channel is closed."),
                TransportCloseReason.Normal,
                closed),
            ObjectDisposedException disposed => new QuicFailure(
                new TransportError(TransportErrorCode.Closed, "The transport is closed."),
                TransportCloseReason.Normal,
                disposed),
            SocketException socket => new QuicFailure(
                new TransportError(TransportErrorCode.Internal, "The network path failed."),
                TransportCloseReason.NetworkError,
                socket),
            IOException io => new QuicFailure(
                new TransportError(TransportErrorCode.Internal, "The network path failed."),
                TransportCloseReason.NetworkError,
                io),
            _ => new QuicFailure(
                new TransportError(TransportErrorCode.Internal, "The QUIC transport failed."),
                TransportCloseReason.NetworkError,
                exception),
        };
    }

    /// <summary>Maps an aborted wait for the peer's control, command, and snapshot streams.</summary>
    /// <param name="listenerShutdown">
    /// Whether the listener's lifetime token, rather than the handshake deadline, caused the abort.
    /// </param>
    /// <returns>
    /// A <see cref="TransportErrorCode.Timeout"/> failure for an expired deadline, or a
    /// <see cref="TransportErrorCode.Closed"/> failure while the listener drains.
    /// </returns>
    /// <remarks>
    /// The listener cancellation and the handshake deadline both surface as
    /// <see cref="OperationCanceledException"/>. Reporting a shutdown as a timeout would make a
    /// deliberate drain look like a slow or broken peer, so the two are separated here.
    /// </remarks>
    public static QuicFailure MapHandshakeCancellation(bool listenerShutdown) =>
        listenerShutdown
            ? new QuicFailure(
                new TransportError(
                    TransportErrorCode.Closed,
                    "The listener shut down before the peer completed its handshake."),
                TransportCloseReason.ServerShutdown)
            : new QuicFailure(
                new TransportError(
                    TransportErrorCode.Timeout,
                    "The peer did not open its control, command, and snapshot streams in time."),
                TransportCloseReason.Timeout);

    /// <summary>Returns the application close code for a transport close reason.</summary>
    /// <param name="reason">The reason recorded by the session.</param>
    /// <returns>The code sent to the peer.</returns>
    public static long ToApplicationErrorCode(TransportCloseReason reason) => reason switch
    {
        TransportCloseReason.Normal => NormalCloseCode,
        TransportCloseReason.ServerShutdown => ServerShutdownCloseCode,
        TransportCloseReason.ProtocolError => ProtocolErrorCloseCode,
        TransportCloseReason.Timeout => TimeoutCloseCode,
        TransportCloseReason.NetworkError => NetworkErrorCloseCode,
        _ => NormalCloseCode,
    };

    /// <summary>Returns the close reason an application close code represents.</summary>
    /// <param name="code">The peer's application close code, when present.</param>
    /// <returns>The matching close reason.</returns>
    /// <remarks>
    /// The peer's code is authoritative when it is one this transport defines. A missing or unknown
    /// code means the connection failed outside the application protocol, which this transport reports
    /// as <see cref="TransportCloseReason.NetworkError"/>.
    /// </remarks>
    public static TransportCloseReason FromApplicationErrorCode(long? code) => code switch
    {
        null => TransportCloseReason.NetworkError,
        NormalCloseCode => TransportCloseReason.Normal,
        ServerShutdownCloseCode => TransportCloseReason.ServerShutdown,
        ProtocolErrorCloseCode => TransportCloseReason.ProtocolError,
        TimeoutCloseCode => TransportCloseReason.Timeout,
        NetworkErrorCloseCode => TransportCloseReason.NetworkError,
        _ => TransportCloseReason.NetworkError,
    };

    private static QuicFailure MapQuic(QuicException exception) => exception.QuicError switch
    {
        QuicError.ConnectionTimeout => new QuicFailure(
            new TransportError(TransportErrorCode.Timeout, "The QUIC connection timed out."),
            TransportCloseReason.Timeout,
            exception),
        QuicError.ConnectionIdle => new QuicFailure(
            new TransportError(TransportErrorCode.Timeout, "The QUIC connection became idle."),
            TransportCloseReason.Timeout,
            exception),
        QuicError.ConnectionRefused => new QuicFailure(
            new TransportError(TransportErrorCode.Unsupported, "The peer refused the QUIC connection."),
            TransportCloseReason.NetworkError,
            exception),
        QuicError.ConnectionAborted => new QuicFailure(
            exception.ApplicationErrorCode is null
                ? new TransportError(TransportErrorCode.Internal, "The QUIC connection was aborted.")
                : new TransportError(TransportErrorCode.Closed, "The QUIC peer closed the session."),
            FromApplicationErrorCode(exception.ApplicationErrorCode),
            exception),
        QuicError.StreamAborted => MapStreamAborted(exception),
        QuicError.OperationAborted => new QuicFailure(
            new TransportError(TransportErrorCode.Closed, "The QUIC operation was cancelled."),
            TransportCloseReason.Normal,
            exception),
        QuicError.AlpnInUse => new QuicFailure(
            new TransportError(TransportErrorCode.Unsupported, "The ALPN identifier is already in use."),
            TransportCloseReason.ProtocolError,
            exception),
        QuicError.VersionNegotiationError => new QuicFailure(
            new TransportError(TransportErrorCode.Unsupported, "The QUIC version is not supported."),
            TransportCloseReason.ProtocolError,
            exception),
        QuicError.TransportError => new QuicFailure(
            new TransportError(TransportErrorCode.Internal, "A QUIC transport error occurred."),
            TransportCloseReason.NetworkError,
            exception),
        QuicError.CallbackError => new QuicFailure(
            new TransportError(TransportErrorCode.Internal, "A QUIC callback failed."),
            TransportCloseReason.NetworkError,
            exception),
        QuicError.InternalError => new QuicFailure(
            new TransportError(TransportErrorCode.Internal, "An internal QUIC error occurred."),
            TransportCloseReason.NetworkError,
            exception),
        _ => new QuicFailure(
            new TransportError(TransportErrorCode.Internal, "An unexpected QUIC error occurred."),
            TransportCloseReason.NetworkError,
            exception),
    };

    private static QuicFailure MapStreamAborted(QuicException exception)
    {
        // A stream abort carries the application code of the side that aborted it. Without one the
        // stream failed below the application protocol, so it is a network error rather than a close
        // the peer requested.
        if (exception.ApplicationErrorCode is null)
        {
            return new QuicFailure(
                new TransportError(TransportErrorCode.Internal, "The QUIC stream was aborted."),
                TransportCloseReason.NetworkError,
                exception);
        }

        return new QuicFailure(
            new TransportError(TransportErrorCode.Closed, "The QUIC stream was aborted by the peer."),
            FromApplicationErrorCode(exception.ApplicationErrorCode),
            exception);
    }

    /// <summary>The structured failure of a session.</summary>
    /// <param name="Error">The transport error to report.</param>
    /// <param name="CloseReason">The close reason the session records.</param>
    /// <param name="Cause">The underlying exception, retained for diagnostics.</param>
    public readonly record struct QuicFailure(
        TransportError Error,
        TransportCloseReason CloseReason,
        Exception? Cause = null);
}
