using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Simulation.Buffers;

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
        Func<EntityHandle, EntityHandle>? entities,
        CommandBuffer destination);

    private readonly Dictionary<ushort, Decode> _commands = [];

    /// <summary>Builds the decoder from every command the game registers.</summary>
    /// <param name="model">The frozen game model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public ModuleCommandDecoder(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.VisitCommands(this);
    }

    /// <summary>Whether the game registers a command with this number.</summary>
    /// <param name="number">The module command number.</param>
    /// <returns><see langword="true"/> when a decoder exists.</returns>
    public bool Contains(ushort number) => _commands.ContainsKey(number);

    /// <summary>Decodes one command payload and appends it to the buffer.</summary>
    /// <param name="number">The module command number.</param>
    /// <param name="payload">The command payload bytes.</param>
    /// <param name="actor">The actor handle the server resolved for the session.</param>
    /// <param name="entities">Maps entity aliases in the payload to zone-local handles.</param>
    /// <param name="destination">The buffer the typed command is appended to.</param>
    /// <returns><see langword="false"/> when the number is unknown or the payload is malformed.</returns>
    public bool TryDecode(
        ushort number,
        ReadOnlySpan<byte> payload,
        EntityHandle actor,
        Func<EntityHandle, EntityHandle>? entities,
        CommandBuffer destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        return _commands.TryGetValue(number, out var decode)
            && decode(payload, actor, entities, destination);
    }

    /// <inheritdoc />
    public void Contract<T>(string name, ushort number)
        where T : struct, IWireContract<T> =>
        _commands[number] = (payload, actor, entities, destination) =>
        {
            if (!WireContract.TryRead<T>(payload, entities, out var command))
            {
                return false;
            }

            destination.Add(new PlayerCommand<T>(actor, command));
            return true;
        };
}
