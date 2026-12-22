using System.Globalization;
using ProtocolErrorMessage = CryBits.Networking.Messages.ProtocolError;

namespace CryBits.Networking.Errors;

/// <summary>
/// Stable protocol rejection codes. The numeric values are part of the wire
/// contract: they are written into the generated <c>ProtocolError</c> message and
/// must never be renumbered.
/// </summary>
public enum ProtocolErrorCode : ushort
{
    /// <summary>No failure. Never sent on the wire.</summary>
    None = 0,

    /// <summary>
    /// The frame header, payload bounds, or checksum was invalid, or a decoded
    /// payload field is semantically invalid.
    /// </summary>
    /// <remarks>
    /// The second case covers a structurally valid frame whose field values cannot
    /// be satisfied, such as a zero zone id, an empty session token, or a zero
    /// announced rate. No separate wire code exists for it: the peer sent a payload
    /// this build must not retry.
    /// </remarks>
    BadFrame = 1,

    /// <summary>The message id is not declared by the protocol schema.</summary>
    UnknownMessage = 2,

    /// <summary>The protocol major version or a required capability is missing.</summary>
    VersionMismatch = 3,

    /// <summary>The peers were built from different protocol schemas.</summary>
    SchemaMismatch = 4,

    /// <summary>The supplied credentials were rejected.</summary>
    AuthFailed = 5,

    /// <summary>The selected character does not belong to the account.</summary>
    CharacterNotFound = 6,

    /// <summary>The content revision cannot satisfy the requested zone.</summary>
    ContentMismatch = 7,

    /// <summary>The peer sent a message the handshake state does not accept.</summary>
    InvalidState = 8,

    /// <summary>The peer exceeds an agreed rate limit.</summary>
    RateLimited = 9,

    /// <summary>A caller-supplied deadline expired.</summary>
    Timeout = 10,

    /// <summary>The local side failed for a reason it does not expose.</summary>
    Internal = 11,
}

/// <summary>
/// A structured protocol rejection produced or received by the local side.
/// </summary>
/// <param name="Code">Stable rejection code.</param>
/// <param name="Detail">Deterministic, non-sensitive explanation.</param>
/// <remarks>
/// <para>
/// This is the typed domain form of the generated wire message
/// <see cref="CryBits.Networking.Messages.ProtocolError"/>. The domain name is
/// deliberately different from the generated message type so a file that imports
/// both namespaces cannot silently bind to the wrong one; use
/// <see cref="ToMessage"/> and <see cref="FromMessage"/> to cross the boundary.
/// </para>
/// <para>
/// A locally produced detail is diagnostic text that a peer may display and a
/// server may log, so it must never contain credentials, session tokens, or other
/// secrets. The handshake state machines never copy an <c>Authenticate</c> payload
/// into an error.
/// </para>
/// <para>
/// A detail received from a peer is untrusted. <see cref="FromMessage"/> sanitizes
/// control characters and caps the retained text at
/// <see cref="MaxPeerDetailLength"/> characters, and <see cref="ToString"/> applies
/// the same bound, so the "never log a peer detail verbatim" rule is self-enforcing
/// for values built through this type. Log the numeric code and, when needed, the
/// bounded excerpt; mapping an unknown wire code keeps the raw value at the start of
/// the detail so local diagnosis still shows what the peer sent.
/// </para>
/// </remarks>
public readonly record struct ProtocolRejection(ProtocolErrorCode Code, string Detail)
{
    /// <summary>
    /// Longest peer-supplied detail retained by <see cref="FromMessage"/> and
    /// re-emitted by <see cref="ToString"/>, in characters.
    /// </summary>
    public const int MaxPeerDetailLength = 200;

    private const string TruncationMarker = "...";

    /// <summary>The numeric value written into the wire message.</summary>
    public ushort WireCode => (ushort)Code;

    /// <summary>Builds a rejection from a fatal framing failure.</summary>
    /// <param name="error">Framing failure to translate.</param>
    /// <returns>A rejection whose code classifies the framing failure.</returns>
    /// <remarks>
    /// Only fatal frame failures are accepted. <see cref="Framing.FrameErrorCode.TruncatedHeader"/>
    /// and <see cref="Framing.FrameErrorCode.TruncatedPayload"/> mean "the input is
    /// incomplete, read more bytes and retry", so translating them into a rejection
    /// would turn a partial read into a connection failure.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="error"/> is not a fatal framing failure.
    /// </exception>
    public static ProtocolRejection FromFrame(in Framing.FrameError error)
    {
        ProtocolErrorCode code = error.Code switch
        {
            Framing.FrameErrorCode.UnknownMessage => ProtocolErrorCode.UnknownMessage,
            Framing.FrameErrorCode.UnknownChannel => ProtocolErrorCode.BadFrame,
            Framing.FrameErrorCode.OversizePayload => ProtocolErrorCode.BadFrame,
            Framing.FrameErrorCode.CrcMismatch => ProtocolErrorCode.BadFrame,
            Framing.FrameErrorCode.UnknownFlags => ProtocolErrorCode.BadFrame,
            Framing.FrameErrorCode.TrailingBytes => ProtocolErrorCode.BadFrame,
            _ => throw new ArgumentOutOfRangeException(
                nameof(error),
                error.Code,
                "Only fatal framing failures can be reported to the peer; truncated input means read more bytes."),
        };

        return new ProtocolRejection(code, error.Detail);
    }

    /// <summary>Projects this rejection onto the generated wire message.</summary>
    /// <returns>The payload to send to the peer.</returns>
    public ProtocolErrorMessage ToMessage()
    {
        return new ProtocolErrorMessage(WireCode, Detail ?? string.Empty);
    }

    /// <summary>Reads a rejection received from a peer.</summary>
    /// <param name="message">Wire payload received from the peer.</param>
    /// <returns>
    /// The typed rejection. A code this build does not know is reported as
    /// <see cref="ProtocolErrorCode.Internal"/> and the raw wire value is kept at
    /// the start of <see cref="Detail"/>, so the peer's value is never lost or
    /// mistaken for a known failure.
    /// </returns>
    /// <remarks>
    /// The peer detail is sanitized and bounded here, at the boundary: control
    /// characters become <c>?</c> and only
    /// <see cref="MaxPeerDetailLength"/> characters survive, followed by
    /// <c>...</c> when the peer sent more. The numeric code is kept exactly as
    /// received. The result is still untrusted and must not be logged verbatim.
    /// </remarks>
    public static ProtocolRejection FromMessage(in ProtocolErrorMessage message)
    {
        ushort wire = message.Code;
        string detail = SanitizeDetail(message.Detail);

        if (wire is >= 1 and <= (ushort)ProtocolErrorCode.Internal)
        {
            return new ProtocolRejection((ProtocolErrorCode)wire, detail);
        }

        return new ProtocolRejection(
            ProtocolErrorCode.Internal,
            SanitizeDetail(
                "Unknown peer error code " + wire.ToString(CultureInfo.InvariantCulture) + ": " + detail));
    }

    /// <summary>Returns the code and a bounded, sanitized detail.</summary>
    /// <returns>A deterministic description of the rejection.</returns>
    /// <remarks>
    /// The detail is bounded even for a value constructed directly, so a log sink
    /// that formats a rejection cannot emit unbounded peer text.
    /// </remarks>
    public override string ToString()
    {
        return Code.ToString() + ": " + SanitizeDetail(Detail);
    }

    private static string SanitizeDetail(string? detail)
    {
        if (string.IsNullOrEmpty(detail))
        {
            return string.Empty;
        }

        int length = detail.Length < MaxPeerDetailLength ? detail.Length : MaxPeerDetailLength;
        var chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            char value = detail[i];
            chars[i] = char.IsControl(value) ? '?' : value;
        }

        return detail.Length > MaxPeerDetailLength
            ? new string(chars) + TruncationMarker
            : new string(chars);
    }
}
