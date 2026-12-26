using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Registration;

namespace CryBits.Server.Replication;

/// <summary>
/// Turns a command frame into the zone's command buffer: movement input, which the client predicts, and
/// every command a feature or a module registers.
/// </summary>
/// <remarks>
/// The actor and every target are resolved through the session's <see cref="ObserverAliasTable"/>, never
/// taken from the payload, so a client cannot act as another character or name what it cannot see. The
/// payload sequence must equal the frame sequence. A failure becomes a
/// <see cref="CommandValidationException"/>, which ingress answers with a rejection.
/// </remarks>
public sealed class GameplayCommandMessageDecoder : ICommandMessageDecoder
{
    private readonly InterestManager _interest;
    private readonly ModuleCommandDecoder _modules;

    /// <summary>Creates the decoder over the tick's interest manager.</summary>
    /// <param name="interest">The manager that owns the observer alias tables.</param>
    /// <param name="modules">The command table of the game; the engine's own game when omitted.</param>
    /// <exception cref="ArgumentNullException"><paramref name="interest"/> is <see langword="null"/>.</exception>
    public GameplayCommandMessageDecoder(InterestManager interest, ModuleCommandDecoder? modules = null)
    {
        _interest = interest ?? throw new ArgumentNullException(nameof(interest));
        _modules = modules ?? new ModuleCommandDecoder(RpgServer.CreateDefaultGame());
    }

    /// <summary>The interest manager whose alias tables resolve the acting entity and every target.</summary>
    public InterestManager Interest => _interest;

    /// <inheritdoc />
    public CommandPolicy PolicyOf(in CommandFrame frame) =>
        frame.MessageId == MessageIds.ModuleCommand
        && MessageRegistry.TryRead(MessageIds.ModuleCommand, frame.Payload.Span, out object? decoded)
        && decoded is ModuleCommand command
            ? _modules.PolicyOf(command.Contract)
            : default;

    /// <inheritdoc />
    /// <exception cref="CommandValidationException">The frame cannot become a command.</exception>
    public CommandDecodeStatus Decode(in CommandFrame frame, CommandBuffer destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (frame.MessageId is not (MessageIds.ModuleCommand or MessageIds.Move))
        {
            return CommandDecodeStatus.UnknownMessage;
        }

        if (!_interest.TryGetObserver(frame.SessionId, out ObserverInterest observer)
            || observer.Zone != frame.Zone)
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The session has no observer in the zone the command names.");
        }

        if (!observer.Aliases.TryGetAlias(frame.Actor, out WireEntityId actorAlias))
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The acting entity has no session alias; the command cannot name it.");
        }

        if (!MessageRegistry.TryRead(frame.MessageId, frame.Payload.Span, out object? decoded))
        {
            return CommandDecodeStatus.MalformedPayload;
        }

        switch (decoded)
        {
            case Move move:
                Check(move.Actor, move.Sequence, actorAlias, frame.Sequence);
                try
                {
                    destination.Add(new MoveCommand(frame.Actor, move.Sequence, move.Heading, move.Mode));
                }
                catch (ArgumentException exception)
                {
                    throw new CommandValidationException(CommandRejectionReason.OutOfRange, exception.Message);
                }

                return CommandDecodeStatus.Decoded;

            case ModuleCommand command:
                Check(command.Actor, command.Sequence, actorAlias, frame.Sequence);
                bool accepted = _modules.TryDecode(
                    command.Contract,
                    command.Payload.Span,
                    frame.Actor,
                    command.Sequence,
                    handle => observer.Aliases.TryResolve(new WireEntityId(handle.Index), out EntityHandle resolved)
                        ? resolved
                        : null,
                    destination,
                    out bool unresolvedTarget);
                if (unresolvedTarget)
                {
                    throw new CommandValidationException(
                        CommandRejectionReason.UnknownTarget,
                        "A command target alias does not resolve to an entity the session can see.");
                }

                return accepted ? CommandDecodeStatus.Decoded : CommandDecodeStatus.MalformedPayload;

            default:
                return CommandDecodeStatus.MalformedPayload;
        }
    }

    private static void Check(uint actor, uint sequence, WireEntityId expected, uint frameSequence)
    {
        if (actor != expected.Value)
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The command named an actor other than the session's character.");
        }

        if (sequence != frameSequence)
        {
            throw new CommandValidationException(
                CommandRejectionReason.InvalidSequence,
                "The command sequence does not match its frame sequence.");
        }
    }
}
