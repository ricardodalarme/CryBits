using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Modules;

/// <summary>What a client view works from.</summary>
/// <param name="Zone">The zone of the entity, with the content of the tick.</param>
/// <param name="Entity">The entity being sent.</param>
/// <param name="IsOwner">Whether the receiving player owns the entity.</param>
public readonly record struct ViewContext(ZoneState Zone, EntityHandle Entity, bool IsOwner);

/// <summary>
/// What a client is sent for a component, when that takes content or other components to work out. A view that
/// only clears fields is <see cref="CryBits.Contracts.Modules.IClientForm{TSelf}"/> on the component.
/// </summary>
/// <returns>The value to send, or <see langword="null"/> to send nothing. An entity may lack the component.</returns>
public delegate T? ClientView<T>(in ViewContext context)
    where T : unmanaged;

/// <summary>The client views of a game. Immutable once the game is built.</summary>
public sealed class ClientViews : IServerRegistry
{
    private readonly Dictionary<Type, object> _views = [];
    private readonly List<Func<ComponentRegistry, (ushort Changed, ushort Resent)?>> _resends = [];

    /// <summary>The view of <typeparamref name="T"/>, or <see langword="null"/> when it is sent as it is stored.</summary>
    public ClientView<T>? Of<T>()
        where T : unmanaged => _views.GetValueOrDefault(typeof(T)) as ClientView<T>;

    /// <summary>The component numbers that resend another when they change, in one zone's world.</summary>
    public IEnumerable<(ushort Changed, ushort Resent)> Resends(ComponentRegistry components)
    {
        foreach (var resend in _resends)
        {
            if (resend(components) is { } pair)
            {
                yield return pair;
            }
        }
    }

    /// <inheritdoc />
    public void Complete(CryBits.Contracts.Modules.GameModel model)
    {
    }

    /// <inheritdoc />
    public bool Handles(Type type) => false;

    internal bool TryAdd<T>(ClientView<T> view)
        where T : unmanaged => _views.TryAdd(typeof(T), view);

    internal void ResendWhenChanged<TChanged, TResent>()
        where TChanged : unmanaged
        where TResent : unmanaged =>
        _resends.Add(static components =>
            components.TryGet<TChanged>(out var changed) && components.TryGet<TResent>(out var resent)
                ? (changed.Id, resent.Id)
                : null);
}
