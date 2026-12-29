using System.Collections.Immutable;

namespace CryBits.Client.Replication;

/// <summary>One component a snapshot carried: the struct itself, or a change to the one already held.</summary>
public sealed class ReplicaComponent
{
    private readonly object? _value;
    private readonly Func<object?, object>? _over;

    /// <summary>A whole component.</summary>
    /// <param name="value">The component struct.</param>
    public ReplicaComponent(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Type = value.GetType();
        _value = value;
    }

    /// <summary>A change to a component.</summary>
    /// <param name="type">The component struct type.</param>
    /// <param name="over">Returns the component from the one held, which is <see langword="null"/> when none is.</param>
    public ReplicaComponent(Type type, Func<object?, object> over)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(over);
        Type = type;
        _over = over;
    }

    /// <summary>The component struct type.</summary>
    public Type Type { get; }

    /// <summary>The component after this record, given the one held.</summary>
    /// <param name="held">The component held so far, or <see langword="null"/>.</param>
    public object Over(object? held) => _over is null ? _value! : _over(held);
}

/// <summary>
/// The components one snapshot record carried for an entity.
/// </summary>
/// <remarks>
/// <para>
/// A spawn carries every component the client may see; an update carries only those that changed. A component
/// that is absent is not part of the record, never reset to a default.
/// </para>
/// <para>
/// A component this build does not know, or one whose body does not fit, is dropped while decoding, so it
/// reduces the set instead of rejecting the snapshot.
/// </para>
/// </remarks>
/// <param name="Components">The components, in wire order.</param>
public readonly record struct ReplicaComponentSet(ImmutableArray<ReplicaComponent> Components)
{
    /// <summary>A set with no components.</summary>
    public static ReplicaComponentSet Empty => new([]);

    /// <summary>A set of whole components.</summary>
    /// <param name="components">Component structs; a <see langword="null"/> one is left out.</param>
    public static ReplicaComponentSet Of(params object?[] components)
    {
        ArgumentNullException.ThrowIfNull(components);
        return new([.. components.Where(static c => c is not null).Select(static c => new ReplicaComponent(c!))]);
    }

    /// <summary>Returns whether the set carries nothing.</summary>
    public bool IsEmpty => Components.IsDefaultOrEmpty;

    /// <summary>Returns whether the set carries a component.</summary>
    public bool Has<T>()
        where T : unmanaged
    {
        if (!Components.IsDefaultOrEmpty)
        {
            foreach (var component in Components)
            {
                if (component.Type == typeof(T))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>A component of the set as it applies to an entity that holds none.</summary>
    /// <returns>The component, or <see langword="null"/> when the set does not carry it.</returns>
    public T? Find<T>()
        where T : unmanaged
    {
        if (!Components.IsDefaultOrEmpty)
        {
            foreach (var component in Components)
            {
                if (component.Type == typeof(T))
                {
                    return (T)component.Over(null);
                }
            }
        }

        return null;
    }
}
