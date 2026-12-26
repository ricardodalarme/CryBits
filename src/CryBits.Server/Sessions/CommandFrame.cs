using CryBits.Contracts.Common;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Simulation.Buffers;

namespace CryBits.Server.Sessions;

/// <summary>
/// One already frame-decoded command addressed to the simulation.
/// </summary>
/// <remarks>
/// <para>
/// The frame arrives from the actor as an opaque copy of the transport payload, which is one complete
/// W5-C stream frame. Ingress decodes the frame first, then this value carries the parts the typed
/// decoder needs: the owner session, the zone the acting entity lives in, the resolved actor handle, and
/// the per-channel frame sequence.
/// </para>
/// <para>
/// The sequence is the frame's per-channel sequence, and it is the same value the typed command carries.
/// Ordering commands by <c>(SessionId, Sequence)</c> therefore orders them by the transport sequence the
/// client sent, which is the only sequence the client can acknowledge.
/// </para>
/// </remarks>
/// <param name="SessionId">The session that sent the command.</param>
/// <param name="Zone">The zone the session's character observes.</param>
/// <param name="Actor">The zone-local handle resolved from the session's character.</param>
/// <param name="Sequence">The non-zero per-channel frame sequence.</param>
/// <param name="Channel">The protocol channel the frame arrived on.</param>
/// <param name="MessageId">The schema-declared message identity of the command.</param>
/// <param name="Payload">The frame payload, without the header.</param>
public readonly record struct CommandFrame(
    SessionId SessionId,
    ZoneId Zone,
    EntityHandle Actor,
    uint Sequence,
    MessageChannel Channel,
    ushort MessageId,
    ReadOnlyMemory<byte> Payload);

/// <summary>
/// How a typed command decoder handled one frame.
/// </summary>
public enum CommandDecodeStatus
{
    /// <summary>The payload was decoded and its command appended to the destination buffer.</summary>
    Decoded = 0,

    /// <summary>The message identity is not a gameplay command this build understands.</summary>
    UnknownMessage = 1,

    /// <summary>The payload is not a valid encoding of the declared message.</summary>
    MalformedPayload = 2,
}

/// <summary>
/// Converts a decoded command frame into one typed simulation command.
/// </summary>
/// <remarks>
/// <para>
/// This is the only place a wire payload becomes a command struct. The decoder appends to the zone's
/// <see cref="CommandBuffer"/> and therefore keeps the typed command allocation-free and unboxed; ingress
/// never holds an <see cref="object"/> command.
/// </para>
/// <para>
/// The decoder is expected to build the command through its contract constructor, so an out-of-range slot,
/// an absent target, a non-cardinal direction, or a non-zero-sequence violation raises
/// <see cref="CryBits.Contracts.Common.CommandValidationException"/>. Ingress converts that
/// exception into a <see cref="CommandRejectedEvent"/> and keeps the session and the tick alive.
/// </para>
/// <para>
/// Message identities, payload layouts, and field order belong to the protocol schema. A decoder is bound
/// once per host by the composition root.
/// </para>
/// </remarks>
/// <summary>What a command declares about who may send it and how often. The default restricts nothing.</summary>
/// <param name="Command">The command number.</param>
/// <param name="PerSecond">The most one session may send in a second, or zero for no limit of its own.</param>
/// <param name="RefusedWhileDead">Whether a dead character is refused.</param>
public readonly record struct CommandPolicy(ushort Command, int PerSecond, bool RefusedWhileDead);

public interface ICommandMessageDecoder
{
    /// <summary>What the command of a frame declares.</summary>
    CommandPolicy PolicyOf(in CommandFrame frame) => default;


    /// <summary>Decodes one frame into the tick's command buffer.</summary>
    /// <param name="frame">The decoded frame and its resolved actor.</param>
    /// <param name="destination">The zone buffer the typed command is appended to.</param>
    /// <returns>What the decoder did.</returns>
    CommandDecodeStatus Decode(in CommandFrame frame, CommandBuffer destination);
}

/// <summary>
/// The decoder a host uses when it has deliberately not bound the generated gameplay decoder.
/// </summary>
/// <remarks>
/// <para>
/// The gameplay schema now declares the command messages, so the composition root binds
/// <c>GameplayCommandMessageDecoder</c> (ADR-056) and this type is <b>not</b> registered. It remains as the
/// explicit "this host accepts no command" binding a test or a diagnostic host can select; it reports every
/// frame as <see cref="CommandDecodeStatus.UnknownMessage"/> instead of pretending to decode it.
/// </para>
/// <para>
/// Never compose it next to the real decoder with <c>TryAddEnumerable</c>: the last registration wins and a
/// silently unbound placeholder would reject every command while the host reports the channel as bound
/// (ADR-055).
/// </para>
/// </remarks>
public sealed class UnboundCommandMessageDecoder : ICommandMessageDecoder
{
    /// <summary>The shared instance.</summary>
    public static UnboundCommandMessageDecoder Instance { get; } = new();

    /// <inheritdoc />
    public CommandDecodeStatus Decode(in CommandFrame frame, CommandBuffer destination) =>
        CommandDecodeStatus.UnknownMessage;
}

/// <summary>
/// Receives the rejection facts ingress produces.
/// </summary>
/// <remarks>
/// A rejection is a fact, not an exception: the command changed nothing, the session stays open, and the
/// tick continues. The sink is the seam replication uses to send the fact to the client; a host that has
/// no replication yet counts the rejection through <see cref="IngressMetrics"/>.
/// </remarks>
public interface ICommandRejectionSink
{
    /// <summary>Records one rejection fact.</summary>
    /// <param name="rejection">The immutable rejection.</param>
    void Reject(in CommandRejectedEvent rejection);
}

/// <summary>
/// A rejection sink that discards the fact after the ingress metrics counted it.
/// </summary>
/// <remarks>
/// Discarding is explicit: it is the correct binding for a server whose replication package is not
/// registered yet, and every rejection is still counted by reason and logged at debug level.
/// </remarks>
public sealed class DiscardingCommandRejectionSink : ICommandRejectionSink
{
    /// <summary>The shared instance.</summary>
    public static DiscardingCommandRejectionSink Instance { get; } = new();

    /// <inheritdoc />
    public void Reject(in CommandRejectedEvent rejection)
    {
    }
}
