using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Server.Ingress;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Modules;
using CryBits.Contracts.Common;
using System.Reflection;

namespace CryBits.Server.Replication;

/// <summary>Decodes module commands from the game's contract table into the typed command buffer.</summary>
/// <remarks>
/// Built once from the frozen <see cref="GameModel"/> at startup. A command is appended as
/// <see cref="PlayerCommand{T}"/> with the actor the server resolved, never with an actor the client named.
/// </remarks>
public sealed class ModuleCommandDecoder : IContractVisitor
{
    private delegate bool Decode(
        ReadOnlySpan<byte> payload,
        EntityHandle actor,
        uint sequence,
        Func<EntityHandle, EntityHandle?>? entities,
        CommandBuffer destination,
        out bool unresolvedTarget);

    private readonly Dictionary<ushort, Decode> _commands = [];
    private readonly Dictionary<ushort, CommandPolicy> _policies = [];
    private readonly ServerModel? _server;

    /// <summary>Builds the decoder from every command the game registers.</summary>
    /// <param name="model">The frozen game model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public ModuleCommandDecoder(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _server = model.FindPart<ServerModel>();
        model.VisitCommands(this);
    }

    /// <summary>Whether the game registers a command with this number.</summary>
    /// <param name="number">The module command number.</param>
    /// <returns><see langword="true"/> when a decoder exists.</returns>
    public bool Contains(ushort number) => _commands.ContainsKey(number);

    /// <summary>What a command declares about who may send it and how often.</summary>
    /// <param name="number">The module command number.</param>
    public CommandPolicy PolicyOf(ushort number) => _policies.GetValueOrDefault(number);

    /// <summary>Decodes one command payload and appends it to the buffer.</summary>
    /// <param name="number">The module command number.</param>
    /// <param name="payload">The command payload bytes.</param>
    /// <param name="actor">The actor handle the server resolved for the session.</param>
    /// <param name="sequence">The frame sequence the command was sent with.</param>
    /// <param name="entities">
    /// Maps entity aliases in the payload to zone-local handles, returning <see langword="null"/> when the
    /// observer cannot resolve an alias.
    /// </param>
    /// <param name="destination">The buffer the typed command is appended to.</param>
    /// <param name="unresolvedTarget">
    /// <see langword="true"/> when the payload was well formed but named an alias the observer cannot
    /// resolve; the command is not appended.
    /// </param>
    /// <returns><see langword="false"/> when the number is unknown, the payload is malformed, or a target alias is unresolved.</returns>
    public bool TryDecode(
        ushort number,
        ReadOnlySpan<byte> payload,
        EntityHandle actor,
        uint sequence,
        Func<EntityHandle, EntityHandle?>? entities,
        CommandBuffer destination,
        out bool unresolvedTarget)
    {
        ArgumentNullException.ThrowIfNull(destination);
        unresolvedTarget = false;
        return _commands.TryGetValue(number, out var decode)
            && decode(payload, actor, sequence, entities, destination, out unresolvedTarget);
    }

    /// <inheritdoc />
    public void Contract<T>(string name, ushort number)
        where T : struct, IWireContract<T>
    {
        if (typeof(T).GetCustomAttribute<CommandAttribute>() is { } declared)
        {
            _policies[number] = new CommandPolicy(number, declared.PerSecond, !declared.WorksWhileDead);
        }

        _commands[number] = (
            ReadOnlySpan<byte> payload,
            EntityHandle actor,
            uint sequence,
            Func<EntityHandle, EntityHandle?>? entities,
            CommandBuffer destination,
            out bool unresolvedTarget) =>
        {
            unresolvedTarget = false;
            var unresolved = false;
            EntityHandle Translate(EntityHandle handle)
            {
                if (handle.IsNone || entities is null)
                {
                    return handle;
                }

                if (entities(handle) is { } resolved)
                {
                    return resolved;
                }

                unresolved = true;
                return EntityHandle.None;
            }

            if (!WireContract.TryRead<T>(payload, Translate, out var command))
            {
                return false;
            }

            if (unresolved)
            {
                unresolvedTarget = true;
                return false;
            }

            var received = new PlayerCommand<T>(actor, sequence, command);
            try
            {
                if (_server is null)
                {
                    destination.Add(received);
                }
                else
                {
                    _server.Receive(received, destination);
                }
            }
            catch (ArgumentException exception)
            {
                throw new CommandValidationException(CommandRejectionReason.OutOfRange, exception.Message);
            }

            return true;
        };
    }
}
