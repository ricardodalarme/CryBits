using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// A scoped, mutable view of one component value.
/// </summary>
/// <typeparam name="T">The unmanaged component value type.</typeparam>
/// <remarks>
/// <para>
/// A scope cannot escape its <c>using</c> block. On <see cref="Dispose"/> it bumps the world's global
/// revision, stores that revision on the component, marks the entity and component dirty, and ensures
/// the component bit is set in the entity signature. A no-op write still bumps the revision; systems
/// are expected to avoid no-op writes and encoders coalesce.
/// </para>
/// <para>
/// The scope is the only way to obtain a mutable component reference. There is no public mutable
/// column and no setter that bypasses change tracking.
/// </para>
/// </remarks>
public ref struct WriteScope<T>
    where T : unmanaged
{
    private readonly World _world;
    private readonly ComponentColumn<T> _column;
    private readonly EntityHandle _entity;
    private ref T _value;
    private bool _disposed;

    /// <summary>Initializes a scope over a live component value. Created by <see cref="World.Write{T}"/>.</summary>
    internal WriteScope(ref T value, World world, ComponentColumn<T> column, EntityHandle entity)
    {
        _value = ref value;
        _world = world;
        _column = column;
        _entity = entity;
        _disposed = false;
    }

    /// <summary>A mutable reference to the component value.</summary>
    public ref T Value => ref _value;

    /// <summary>Commits the write: bumps revisions, sets the signature bit, and marks the component dirty.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _world.CommitWrite(_column, _entity);
    }
}
