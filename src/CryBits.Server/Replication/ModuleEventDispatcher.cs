using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Server.Interest;
using CryBits.Simulation.Buffers;

namespace CryBits.Server.Replication;

/// <summary>
/// Captures and fans out the module events of the game's frozen <see cref="GameModel"/>.
/// </summary>
/// <remarks>
/// A module system emits a fact as <see cref="ToPlayer{T}"/> or <see cref="ToZone{T}"/>. The dispatcher
/// registers both wrappers with each zone's <see cref="TickEventAccumulator"/>, then offers each retained
/// fact to the observer the audience names: a player event only to that player, a zone event to every
/// observer of the zone. The payload travels in a <see cref="ModuleEvent"/> envelope on the control
/// channel.
/// </remarks>
public sealed class ModuleEventDispatcher
{
    private delegate void Capture(TickEventAccumulator accumulator);

    private delegate void Emit(
        ObserverInterest observer,
        EntityHandle localPlayer,
        TickEventAccumulator batch,
        ulong tick,
        Action<ModuleEvent> send);

    private readonly List<(Capture Capture, Emit Emit)> _events = [];

    /// <summary>Builds the dispatcher from every event the game registers.</summary>
    /// <param name="model">The frozen game model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public ModuleEventDispatcher(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.VisitEvents(new Visitor(this));
    }

    /// <summary>Registers every module event type with a zone's accumulator.</summary>
    /// <param name="accumulator">The zone's whole-tick event accumulator.</param>
    /// <exception cref="ArgumentNullException"><paramref name="accumulator"/> is <see langword="null"/>.</exception>
    public void RegisterCaptures(TickEventAccumulator accumulator)
    {
        ArgumentNullException.ThrowIfNull(accumulator);
        foreach (var (capture, _) in _events)
        {
            capture(accumulator);
        }
    }

    /// <summary>Offers every module fact of the tick to one observer.</summary>
    /// <param name="observer">The observer whose alias table resolves the payload entities.</param>
    /// <param name="localPlayer">The zone-local handle of the observer's character.</param>
    /// <param name="batch">The zone's whole-tick batch.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="send">Frames one module event for the observer.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public void Dispatch(
        ObserverInterest observer,
        EntityHandle localPlayer,
        TickEventAccumulator batch,
        ulong tick,
        Action<ModuleEvent> send)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(send);

        foreach (var (_, emit) in _events)
        {
            emit(observer, localPlayer, batch, tick, send);
        }
    }

    private void Add<T>(ushort number)
        where T : struct, IWireContract<T>
    {
        Capture capture = accumulator =>
        {
            accumulator.Register<ToZone<T>>();
            accumulator.Register<ToPlayer<T>>();
        };

        Emit emit = (observer, localPlayer, batch, tick, send) =>
        {
            var zone = batch.Read<ToZone<T>>();
            for (var index = 0; index < zone.Length; index++)
            {
                if (TryEncode(observer, zone[index].Event, out var bytes))
                {
                    send(new ModuleEvent(number, 0, ModuleEventAudience.Zone, tick, bytes));
                }
            }

            var player = batch.Read<ToPlayer<T>>();
            for (var index = 0; index < player.Length; index++)
            {
                if (player[index].Player != localPlayer
                    || !observer.Aliases.TryGetAlias(player[index].Player, out WireEntityId alias)
                    || !TryEncode(observer, player[index].Event, out var payload))
                {
                    continue;
                }

                send(new ModuleEvent(number, alias.Value, ModuleEventAudience.Player, tick, payload));
            }
        };

        _events.Add((capture, emit));
    }

    private static bool TryEncode<T>(ObserverInterest observer, in T value, out ReadOnlyMemory<byte> bytes)
        where T : struct, IWireContract<T>
    {
        var unresolved = false;
        EntityHandle Translate(EntityHandle handle)
        {
            if (handle.IsNone)
            {
                return EntityHandle.None;
            }

            if (observer.Aliases.TryGetAlias(handle, out WireEntityId alias))
            {
                return new EntityHandle(alias.Value, 1);
            }

            unresolved = true;
            return EntityHandle.None;
        }

        try
        {
            byte[] encoded = WireContract.ToBytes(in value, Translate);
            if (unresolved)
            {
                bytes = ReadOnlyMemory<byte>.Empty;
                return false;
            }

            bytes = encoded;
            return true;
        }
        catch (InvalidOperationException)
        {
            bytes = ReadOnlyMemory<byte>.Empty;
            return false;
        }
    }

    private sealed class Visitor(ModuleEventDispatcher dispatcher) : IContractVisitor
    {
        public void Contract<T>(string name, ushort number)
            where T : struct, IWireContract<T> => dispatcher.Add<T>(number);
    }
}
