using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Messages;
using CryBits.Server.Replication.Interest;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Modules;

namespace CryBits.Server.Replication.Events;

/// <summary>
/// Captures and fans out the events of the game's frozen <see cref="GameModel"/>, built in or added by a
/// module.
/// </summary>
/// <remarks>
/// A fact with an audience rule (<c>ServerBuilder.SendEvent</c>) goes to whom the rule says. Any other
/// registered event is emitted as <see cref="ToPlayer{T}"/> or <see cref="ToZone{T}"/>. The payload travels in
/// a <see cref="ModuleEvent"/> envelope on the control channel, in event number order.
/// </remarks>
public sealed class ModuleEventDispatcher
{
    private delegate void Emit(Viewer viewer, TickEventAccumulator batch, ulong tick, Action<ModuleEvent> send);

    private readonly List<Action<TickEventAccumulator>> _captures = [];
    private readonly SortedDictionary<ushort, Emit> _events = [];
    private readonly Dictionary<Type, Delegate> _direct = [];
    private readonly Viewer _viewer = new();
    private int _skipped;

    /// <summary>Builds the dispatcher from every event the game registers.</summary>
    /// <param name="model">The frozen game model.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public ModuleEventDispatcher(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var visitor = new Visitor(this);
        model.VisitEvents(visitor);
        model.FindPart<ServerModel>()?.VisitDeliveries(visitor);
        foreach (var plain in visitor.Plain.Where(p => !visitor.Ruled.Contains(p.Key)))
        {
            plain.Value();
        }
    }

    /// <summary>Registers every event type with a zone's accumulator.</summary>
    /// <param name="accumulator">The zone's whole-tick event accumulator.</param>
    /// <exception cref="ArgumentNullException"><paramref name="accumulator"/> is <see langword="null"/>.</exception>
    public void RegisterCaptures(TickEventAccumulator accumulator)
    {
        ArgumentNullException.ThrowIfNull(accumulator);
        foreach (var capture in _captures)
        {
            capture(accumulator);
        }
    }

    /// <summary>Offers every fact of the tick to one observer.</summary>
    /// <param name="observer">The observer whose alias table resolves the payload entities.</param>
    /// <param name="localPlayer">The zone-local handle of the observer's character.</param>
    /// <param name="batch">The zone's whole-tick batch.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="send">Frames one event for the observer.</param>
    /// <param name="character">The durable character the observer plays; empty hears nothing addressed.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <returns>How many facts this observer was not told: not its audience, or about what it cannot see.</returns>
    public int Dispatch(
        ObserverInterest observer,
        EntityHandle localPlayer,
        TickEventAccumulator batch,
        ulong tick,
        Action<ModuleEvent> send,
        EntityKey character = default
    )
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(send);

        _viewer.Set(observer, localPlayer, character);
        _skipped = 0;
        foreach (var emit in _events.Values)
        {
            emit(_viewer, batch, tick, send);
        }

        return _skipped;
    }

    /// <summary>Offers one fact the host raised itself, outside a zone's batch, to one observer.</summary>
    /// <typeparam name="TFact">A fact with an audience rule.</typeparam>
    /// <param name="fact">The fact.</param>
    /// <param name="observer">The observer.</param>
    /// <param name="localPlayer">The zone-local handle of the observer's character.</param>
    /// <param name="character">The durable character the observer plays.</param>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="send">Frames one event for the observer.</param>
    public void Offer<TFact>(
        in TFact fact,
        ObserverInterest observer,
        EntityHandle localPlayer,
        EntityKey character,
        ulong tick,
        Action<ModuleEvent> send
    )
        where TFact : struct
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(send);
        if (_direct.TryGetValue(typeof(TFact), out var offer))
        {
            _viewer.Set(observer, localPlayer, character);
            ((Action<TFact, Viewer, ulong, Action<ModuleEvent>>)offer)(fact, _viewer, tick, send);
        }
    }

    private static bool TrySend<T>(
        Viewer viewer,
        ushort number,
        in T value,
        uint target,
        byte audience,
        ulong tick,
        Action<ModuleEvent> send
    )
        where T : struct, IWireContract<T>
    {
        var unresolved = false;
        EntityHandle Translate(EntityHandle handle)
        {
            if (handle.IsNone)
            {
                return EntityHandle.None;
            }

            if (viewer.Observer.Aliases.TryGetAlias(handle, out var alias))
            {
                return new EntityHandle(alias.Value, 1);
            }

            unresolved = true;
            return EntityHandle.None;
        }

        byte[] encoded;
        try
        {
            encoded = WireContract.ToBytes(in value, Translate);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        if (unresolved)
        {
            return false;
        }

        send(new ModuleEvent(number, target, audience, tick, encoded));
        return true;
    }

    private void AddPlain<T>(ushort number)
        where T : struct, IWireContract<T>
    {
        _captures.Add(static accumulator =>
        {
            accumulator.Register<ToZone<T>>();
            accumulator.Register<ToPlayer<T>>();
        });

        _events[number] = (viewer, batch, tick, send) =>
        {
            var zone = batch.Read<ToZone<T>>();
            for (var index = 0; index < zone.Length; index++)
            {
                if (!TrySend(viewer, number, zone[index].Event, 0, ModuleEventAudience.Zone, tick, send))
                {
                    _skipped++;
                }
            }

            var player = batch.Read<ToPlayer<T>>();
            for (var index = 0; index < player.Length; index++)
            {
                if (
                    player[index].Player == viewer.Player
                    && viewer.Observer.Aliases.TryGetAlias(player[index].Player, out var alias)
                )
                {
                    TrySend(viewer, number, player[index].Event, alias.Value, ModuleEventAudience.Player, tick, send);
                }
            }
        };
    }

    private void AddRule<TFact, TSent>(ushort number, EventDelivery<TFact, TSent> delivery, int maxPerTick)
        where TFact : struct
        where TSent : struct, IWireContract<TSent>
    {
        Action<TFact, Viewer, ulong, Action<ModuleEvent>> offer = (fact, viewer, tick, send) =>
        {
            if (delivery(in fact, viewer, out var sent))
            {
                TrySend(viewer, number, sent, 0, ModuleEventAudience.Zone, tick, send);
            }
        };

        _direct.Add(typeof(TFact), offer);
        _captures.Add(static accumulator => accumulator.Register<TFact>());
        _events[number] = (viewer, batch, tick, send) =>
        {
            var facts = batch.Read<TFact>();
            var count = 0;
            for (var index = 0; index < facts.Length && count < maxPerTick; index++)
            {
                if (
                    delivery(in facts[index], viewer, out var sent)
                    && TrySend(viewer, number, sent, 0, ModuleEventAudience.Zone, tick, send)
                )
                {
                    count++;
                }
                else
                {
                    _skipped++;
                }
            }
        };
    }

    private sealed class Viewer : IEventViewer
    {
        public ObserverInterest Observer { get; private set; } = null!;

        public EntityHandle Player { get; private set; }

        private EntityKey _character;

        public void Set(ObserverInterest observer, EntityHandle player, EntityKey character) =>
            (Observer, Player, _character) = (observer, player, character);

        public bool Is(EntityKey character) => !_character.IsEmpty && _character.Equals(character);

        public bool Sees(EntityHandle entity) => !entity.IsNone && Observer.Aliases.TryGetAlias(entity, out _);

        public bool SeesPlace(MapId map, WorldPosition at) =>
            map == Observer.Position.Map && Observer.BaseChunks.Contains(ChunkCoord.FromTile(at.ToTile()));
    }

    private sealed class Visitor(ModuleEventDispatcher dispatcher) : IContractVisitor, IEventDeliveryVisitor
    {
        private readonly Dictionary<Type, ushort> _numbers = [];

        public Dictionary<Type, Action> Plain { get; } = [];

        public HashSet<Type> Ruled { get; } = [];

        public void Contract<T>(string name, ushort number)
            where T : struct, IWireContract<T>
        {
            _numbers[typeof(T)] = number;
            Plain[typeof(T)] = () => dispatcher.AddPlain<T>(number);
        }

        public void Delivery<TFact, TSent>(EventDelivery<TFact, TSent> delivery, int maxPerTick)
            where TFact : struct
            where TSent : struct, IWireContract<TSent>
        {
            Ruled.Add(typeof(TSent));
            dispatcher.AddRule(_numbers[typeof(TSent)], delivery, maxPerTick);
        }
    }
}
