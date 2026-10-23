using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// A struct enumerable over live entities that own one component, in ascending slot order.
/// </summary>
/// <typeparam name="T1">The required unmanaged component type.</typeparam>
/// <remarks>
/// Enumerating never allocates: the enumerable and its enumerator are structs and the component
/// columns are captured when the enumerable is created. Order depends only on slot indices, so it is
/// independent of insertion and removal history.
/// </remarks>
public readonly struct QueryEnumerable<T1>
    where T1 : unmanaged
{
    private readonly EntityTable _entities;
    private readonly ComponentColumn<T1> _first;

    internal QueryEnumerable(EntityTable entities, ComponentColumn<T1> first)
    {
        _entities = entities;
        _first = first;
    }

    /// <summary>Creates the struct enumerator.</summary>
    /// <returns>An enumerator positioned before the first matching entity.</returns>
    public Enumerator GetEnumerator() => new(_entities, _first);

    /// <summary>Enumerates the matching entity handles.</summary>
    public struct Enumerator
    {
        private EntityTable.EntityEnumerator _alive;
        private readonly ComponentColumn<T1> _first;

        internal Enumerator(EntityTable entities, ComponentColumn<T1> first)
        {
            _alive = entities.Alive();
            _first = first;
            Current = EntityHandle.None;
        }

        /// <summary>The current matching handle, or <see cref="EntityHandle.None"/> outside the sequence.</summary>
        public EntityHandle Current { get; private set; }

        /// <summary>Advances to the next matching entity.</summary>
        /// <returns><see langword="true"/> when another matching entity was found.</returns>
        public bool MoveNext()
        {
            while (_alive.MoveNext())
            {
                var handle = _alive.Current;
                if (_first.Has(handle))
                {
                    Current = handle;
                    return true;
                }
            }

            Current = EntityHandle.None;
            return false;
        }
    }
}

/// <summary>
/// A struct enumerable over live entities that own two components, in ascending slot order.
/// </summary>
/// <typeparam name="T1">The first required unmanaged component type.</typeparam>
/// <typeparam name="T2">The second required unmanaged component type.</typeparam>
public readonly struct QueryEnumerable<T1, T2>
    where T1 : unmanaged
    where T2 : unmanaged
{
    private readonly EntityTable _entities;
    private readonly ComponentColumn<T1> _first;
    private readonly ComponentColumn<T2> _second;

    internal QueryEnumerable(
        EntityTable entities,
        ComponentColumn<T1> first,
        ComponentColumn<T2> second)
    {
        _entities = entities;
        _first = first;
        _second = second;
    }

    /// <summary>Creates the struct enumerator.</summary>
    /// <returns>An enumerator positioned before the first matching entity.</returns>
    public Enumerator GetEnumerator() => new(_entities, _first, _second);

    /// <summary>Enumerates the matching entity handles.</summary>
    public struct Enumerator
    {
        private EntityTable.EntityEnumerator _alive;
        private readonly ComponentColumn<T1> _first;
        private readonly ComponentColumn<T2> _second;

        internal Enumerator(
            EntityTable entities,
            ComponentColumn<T1> first,
            ComponentColumn<T2> second)
        {
            _alive = entities.Alive();
            _first = first;
            _second = second;
            Current = EntityHandle.None;
        }

        /// <summary>The current matching handle, or <see cref="EntityHandle.None"/> outside the sequence.</summary>
        public EntityHandle Current { get; private set; }

        /// <summary>Advances to the next matching entity.</summary>
        /// <returns><see langword="true"/> when another matching entity was found.</returns>
        public bool MoveNext()
        {
            while (_alive.MoveNext())
            {
                var handle = _alive.Current;
                if (_first.Has(handle) && _second.Has(handle))
                {
                    Current = handle;
                    return true;
                }
            }

            Current = EntityHandle.None;
            return false;
        }
    }
}

/// <summary>
/// A struct enumerable over live entities that own three components, in ascending slot order.
/// </summary>
/// <typeparam name="T1">The first required unmanaged component type.</typeparam>
/// <typeparam name="T2">The second required unmanaged component type.</typeparam>
/// <typeparam name="T3">The third required unmanaged component type.</typeparam>
public readonly struct QueryEnumerable<T1, T2, T3>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
{
    private readonly EntityTable _entities;
    private readonly ComponentColumn<T1> _first;
    private readonly ComponentColumn<T2> _second;
    private readonly ComponentColumn<T3> _third;

    internal QueryEnumerable(
        EntityTable entities,
        ComponentColumn<T1> first,
        ComponentColumn<T2> second,
        ComponentColumn<T3> third)
    {
        _entities = entities;
        _first = first;
        _second = second;
        _third = third;
    }

    /// <summary>Creates the struct enumerator.</summary>
    /// <returns>An enumerator positioned before the first matching entity.</returns>
    public Enumerator GetEnumerator() => new(_entities, _first, _second, _third);

    /// <summary>Enumerates the matching entity handles.</summary>
    public struct Enumerator
    {
        private EntityTable.EntityEnumerator _alive;
        private readonly ComponentColumn<T1> _first;
        private readonly ComponentColumn<T2> _second;
        private readonly ComponentColumn<T3> _third;

        internal Enumerator(
            EntityTable entities,
            ComponentColumn<T1> first,
            ComponentColumn<T2> second,
            ComponentColumn<T3> third)
        {
            _alive = entities.Alive();
            _first = first;
            _second = second;
            _third = third;
            Current = EntityHandle.None;
        }

        /// <summary>The current matching handle, or <see cref="EntityHandle.None"/> outside the sequence.</summary>
        public EntityHandle Current { get; private set; }

        /// <summary>Advances to the next matching entity.</summary>
        /// <returns><see langword="true"/> when another matching entity was found.</returns>
        public bool MoveNext()
        {
            while (_alive.MoveNext())
            {
                var handle = _alive.Current;
                if (_first.Has(handle) && _second.Has(handle) && _third.Has(handle))
                {
                    Current = handle;
                    return true;
                }
            }

            Current = EntityHandle.None;
            return false;
        }
    }
}
