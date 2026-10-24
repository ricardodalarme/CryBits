namespace CryBits.Protocol.Commands;

/// <summary>Classifies why a gameplay command payload was rejected.</summary>
public enum GameplayCommandDecodeErrorCode : byte
{
    /// <summary>No failure occurred.</summary>
    None = 0,

    /// <summary>The message id is not a declared gameplay command.</summary>
    UnknownMessageId = 1,

    /// <summary>The payload is truncated, has trailing bytes, or contains an invalid value.</summary>
    MalformedPayload = 2,

    /// <summary>The payload names an actor other than the session's actor.</summary>
    ActorMismatch = 3,

    /// <summary>The command carries the reserved zero sequence.</summary>
    ZeroSequence = 4,

    /// <summary>The payload carries a client-unauthorized value, such as the system chat channel.</summary>
    Unauthorized = 5,

    /// <summary>A slot, amount, target, or content identity is outside its permitted range.</summary>
    OutOfRange = 6,

    /// <summary>The payload sequence does not equal the enclosing frame header sequence.</summary>
    SequenceMismatch = 7,
}

/// <summary>A structured, non-throwing command decode failure.</summary>
/// <param name="Code">Failure classification.</param>
/// <param name="Detail">Deterministic, non-sensitive detail.</param>
public readonly record struct GameplayCommandDecodeError(
    GameplayCommandDecodeErrorCode Code,
    string Detail)
{
    /// <summary>Returns whether this value describes a failure.</summary>
    public bool IsError => Code != GameplayCommandDecodeErrorCode.None;

    /// <inheritdoc />
    public override string ToString() => Code + ": " + Detail;
}

/// <summary>
/// One decoded gameplay command: its kind, actor alias, sequence, and generated
/// typed payload.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Payload"/> is the generated <c>CryBits.Protocol.Messages</c>
/// payload type for <see cref="Kind"/>. The decoder never boxes a typed W3-B
/// simulation command: the protocol layer may not reference
/// <c>CryBits.Simulation.Contracts</c>, so the server ingress adapter maps this
/// wire payload onto the typed command after it has resolved session ownership.
/// </para>
/// <para>
/// The future W7-D adapter owns the identity invariants, because only the
/// server session can enforce them:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <see cref="Sequence"/> must equal the enclosing frame header sequence. The
/// client allocates one monotonic sequence, writes it into both the payload and
/// the frame, and the server rejects a mismatch instead of trusting either one.
/// </description></item>
/// <item><description>
/// <see cref="Actor"/> is a session-scoped alias. The server resolves the
/// session's <c>EntityKey</c>/<c>EntityHandle</c> through a server-owned reverse
/// lookup and passes that alias as the decoder's expected actor; the payload is
/// never allowed to name another actor.
/// </description></item>
/// <item><description>
/// Target aliases are resolved by the same server-owned lookup. A target alias
/// the session does not own or cannot see is rejected before a typed command is
/// appended.
/// </description></item>
/// </list>
/// </remarks>
/// <param name="Kind">The command kind.</param>
/// <param name="Actor">The session-scoped actor alias carried by the payload.</param>
/// <param name="Sequence">The non-zero client sequence carried by the payload.</param>
/// <param name="Payload">The generated typed payload.</param>
public readonly record struct DecodedGameplayCommand(
    GameplayCommandKind Kind,
    uint Actor,
    uint Sequence,
    object Payload);
