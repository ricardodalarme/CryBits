using System.Globalization;
using CryBits.Networking.Errors;

namespace CryBits.Networking.Messages;

/// <summary>Converts between <see cref="ProtocolRejection"/> and the wire <see cref="ProtocolError"/> message.</summary>
public static class ProtocolRejectionMessages
{
    extension(ProtocolRejection rejection)
    {
        /// <summary>Projects this rejection onto the generated wire message.</summary>
        /// <returns>The payload to send to the peer.</returns>
        public ProtocolError ToMessage()
        {
            return new ProtocolError(rejection.WireCode, rejection.Detail ?? string.Empty);
        }
    }

    extension(ProtocolRejection)
    {
        /// <summary>Reads a rejection received from a peer.</summary>
        /// <param name="message">Wire payload received from the peer.</param>
        /// <returns>
        /// The typed rejection. A code this build does not know is reported as
        /// <see cref="ProtocolErrorCode.Internal"/> and the raw wire value is kept at
        /// the start of <see cref="ProtocolRejection.Detail"/>, so the peer's value is never lost or
        /// mistaken for a known failure.
        /// </returns>
        /// <remarks>
        /// The peer detail is sanitized and bounded here, at the boundary: control
        /// characters become <c>?</c> and only
        /// <see cref="ProtocolRejection.MaxPeerDetailLength"/> characters survive, followed by
        /// <c>...</c> when the peer sent more. The numeric code is kept exactly as
        /// received. The result is still untrusted and must not be logged verbatim.
        /// </remarks>
        public static ProtocolRejection FromMessage(in ProtocolError message)
        {
            var wire = message.Code;
            var detail = ProtocolRejection.SanitizeDetail(message.Detail);

            if (wire is >= 1 and <= (ushort)ProtocolErrorCode.Internal)
            {
                return new ProtocolRejection((ProtocolErrorCode)wire, detail);
            }

            return new ProtocolRejection(
                ProtocolErrorCode.Internal,
                ProtocolRejection.SanitizeDetail(
                    "Unknown peer error code " + wire.ToString(CultureInfo.InvariantCulture) + ": " + detail
                )
            );
        }
    }
}
