// The mapper unit tests construct System.Net.Quic exceptions directly, which is platform-annotated.
#pragma warning disable CA1416

using CryBits.Net.Abstractions;
using CryBits.Net.Quic;
using System.Net.Quic;

namespace CryBits.Net.Tests.Quic;

/// <summary>
/// Covers the mapping from platform QUIC failures to the transport error and close vocabularies.
/// </summary>
/// <remarks>
/// These tests need no QUIC socket, so they run on every platform. The mapper is public precisely so
/// this coverage does not require <c>InternalsVisibleTo</c>.
/// </remarks>
public sealed class QuicErrorMapperTests
{
    [Fact]
    public void StreamAborted_WithProtocolErrorCode_MapsToProtocolError()
    {
        var failure = QuicErrorMapper.Map(StreamAborted(QuicErrorMapper.ProtocolErrorCloseCode));

        Assert.Equal(TransportCloseReason.ProtocolError, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Closed, failure.Error.Code);
        Assert.NotNull(failure.Cause);
    }

    [Fact]
    public void StreamAborted_WithTimeoutCode_MapsToTimeout()
    {
        var failure = QuicErrorMapper.Map(StreamAborted(QuicErrorMapper.TimeoutCloseCode));

        Assert.Equal(TransportCloseReason.Timeout, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Closed, failure.Error.Code);
    }

    [Fact]
    public void StreamAborted_WithoutAnApplicationCode_MapsToNetworkError()
    {
        var failure = QuicErrorMapper.Map(new QuicException(QuicError.StreamAborted, null, "aborted"));

        Assert.Equal(TransportCloseReason.NetworkError, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Internal, failure.Error.Code);
    }

    [Theory]
    [InlineData(0, TransportCloseReason.Normal)]
    [InlineData(1, TransportCloseReason.ServerShutdown)]
    [InlineData(2, TransportCloseReason.ProtocolError)]
    [InlineData(3, TransportCloseReason.Timeout)]
    [InlineData(4, TransportCloseReason.NetworkError)]
    public void ConnectionAborted_UsesThePeerApplicationCode(long code, TransportCloseReason expected)
    {
        var exception = new QuicException(QuicError.ConnectionAborted, code, "closed");
        var failure = QuicErrorMapper.Map(exception);

        Assert.Equal(expected, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Closed, failure.Error.Code);
    }

    [Fact]
    public void ConnectionAborted_WithoutAnApplicationCode_MapsToNetworkError()
    {
        var failure = QuicErrorMapper.Map(new QuicException(QuicError.ConnectionAborted, null, "aborted"));

        Assert.Equal(TransportCloseReason.NetworkError, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Internal, failure.Error.Code);
    }

    [Fact]
    public void ConnectionRefused_MapsToNetworkError()
    {
        var failure = QuicErrorMapper.Map(new QuicException(QuicError.ConnectionRefused, null, "refused"));

        Assert.Equal(TransportCloseReason.NetworkError, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Unsupported, failure.Error.Code);
    }

    [Theory]
    [InlineData(QuicError.ConnectionIdle)]
    [InlineData(QuicError.ConnectionTimeout)]
    public void IdleAndTimedOutConnections_MapToTimeout(QuicError error)
    {
        var failure = QuicErrorMapper.Map(new QuicException(error, null, "timed out"));

        Assert.Equal(TransportCloseReason.Timeout, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Timeout, failure.Error.Code);
    }

    [Fact]
    public void OperationAborted_MapsToAClosedOperation()
    {
        var failure = QuicErrorMapper.Map(new QuicException(QuicError.OperationAborted, null, "cancelled"));

        Assert.Equal(TransportCloseReason.Normal, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Closed, failure.Error.Code);
    }

    [Fact]
    public void EndOfStream_MapsToAProtocolError()
    {
        var failure = QuicErrorMapper.Map(new EndOfStreamException("truncated"));

        Assert.Equal(TransportCloseReason.ProtocolError, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Malformed, failure.Error.Code);
    }

    [Fact]
    public void HandshakeDeadline_MapsToTimeout()
    {
        var failure = QuicErrorMapper.MapHandshakeCancellation(listenerShutdown: false);

        Assert.Equal(TransportCloseReason.Timeout, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Timeout, failure.Error.Code);
    }

    [Fact]
    public void ListenerShutdown_MapsToClosedRatherThanTimeout()
    {
        var failure = QuicErrorMapper.MapHandshakeCancellation(listenerShutdown: true);

        Assert.Equal(TransportCloseReason.ServerShutdown, failure.CloseReason);
        Assert.Equal(TransportErrorCode.Closed, failure.Error.Code);
        Assert.NotEqual(TransportErrorCode.Timeout, failure.Error.Code);
    }

    [Theory]
    [InlineData(TransportCloseReason.Normal)]
    [InlineData(TransportCloseReason.ServerShutdown)]
    [InlineData(TransportCloseReason.ProtocolError)]
    [InlineData(TransportCloseReason.Timeout)]
    [InlineData(TransportCloseReason.NetworkError)]
    public void ApplicationCodes_RoundTrip(TransportCloseReason reason)
    {
        var code = QuicErrorMapper.ToApplicationErrorCode(reason);

        Assert.Equal(reason, QuicErrorMapper.FromApplicationErrorCode(code));
    }

    [Fact]
    public void UnknownApplicationCode_MapsToNetworkError()
    {
        Assert.Equal(TransportCloseReason.NetworkError, QuicErrorMapper.FromApplicationErrorCode(99));
        Assert.Equal(TransportCloseReason.NetworkError, QuicErrorMapper.FromApplicationErrorCode(null));
    }

    [Fact]
    public void MappedMessages_DoNotEchoTheTransportDetail()
    {
        var failure = QuicErrorMapper.Map(
            new QuicException(QuicError.ConnectionAborted, 2, "peer-detail-secret"));

        Assert.DoesNotContain("peer-detail-secret", failure.Error.Message, StringComparison.Ordinal);
    }

    private static QuicException StreamAborted(long? applicationErrorCode) =>
        new(QuicError.StreamAborted, applicationErrorCode, "aborted");
}
