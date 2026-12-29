using CryBits.Networking.Errors;

namespace CryBits.Networking.Framing;

/// <summary>Translates fatal framing failures into <see cref="ProtocolRejection"/> values.</summary>
public static class ProtocolRejectionFraming
{
    extension(ProtocolRejection)
    {
        /// <summary>Builds a rejection from a fatal framing failure.</summary>
        /// <param name="error">Framing failure to translate.</param>
        /// <returns>A rejection whose code classifies the framing failure.</returns>
        /// <remarks>
        /// Only fatal frame failures are accepted. <see cref="FrameErrorCode.TruncatedHeader"/>
        /// and <see cref="FrameErrorCode.TruncatedPayload"/> mean "the input is
        /// incomplete, read more bytes and retry", so translating them into a rejection
        /// would turn a partial read into a connection failure.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="error"/> is not a fatal framing failure.
        /// </exception>
        public static ProtocolRejection FromFrame(in FrameError error)
        {
            var code = error.Code switch
            {
                FrameErrorCode.UnknownMessage => ProtocolErrorCode.UnknownMessage,
                FrameErrorCode.UnknownChannel => ProtocolErrorCode.BadFrame,
                FrameErrorCode.OversizePayload => ProtocolErrorCode.BadFrame,
                FrameErrorCode.CrcMismatch => ProtocolErrorCode.BadFrame,
                FrameErrorCode.UnknownFlags => ProtocolErrorCode.BadFrame,
                FrameErrorCode.TrailingBytes => ProtocolErrorCode.BadFrame,
                _ => throw new ArgumentOutOfRangeException(
                    nameof(error),
                    error.Code,
                    "Only fatal framing failures can be reported to the peer; truncated input means read more bytes."
                ),
            };

            return new ProtocolRejection(code, error.Detail);
        }
    }
}
