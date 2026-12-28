using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// A scoped, mutable view of one component value.
/// </summary>
/// <typeparam name="T">The unmanaged component value type.</typeparam>
/// <remarks>
/// <para>
/// A scope cannot escape its <c>using</c> block. On <see cref="Dispose"/> it validates that the value
/// slot is still the one it captured, then bumps the world's global revision, stores that revision on
/// the component, marks the entity and component dirty, and ensures the component bit is set in the
/// entity signature. A no-op write still bumps the revision; systems are expected to avoid no-op
/// writes and encoders coalesce.
/// </para>
/// <para>
/// The scope is the only way to obtain a mutable component reference. There is no public mutable
/// column and no setter that bypasses change tracking.
/// </para>
/// <para>
/// Structural mutation of the same column while a scope is open (add, remove, clear, or array growth)
/// moves or reallocates value storage, so the captured reference no longer identifies this entity's
/// value. <see cref="Dispose"/> detects that and throws instead of recording a write against the wrong
/// entry, leaving the revision and the change set untouched.
/// </para>
/// </remarks>
public ref struct WriteScope<T>
    where T : unmanaged
{
    private readonly World _world;
    private readonly ComponentColumn<T> _column;
    private readonly EntityHandle _entity;
    private readonly int _denseIndex;
    private readonly ulong _structuralVersion;
    private ref T _value;
    private bool _disposed;

    /// <summary>Initializes a scope over a live component value. Created by <see cref="World.Write{T}"/>.</summary>
    internal WriteScope(
        ref T value,
        World world,
        ComponentColumn<T> column,
        EntityHandle entity,
        int denseIndex,
        ulong structuralVersion
    )
    {
        _value = ref value;
        _world = world;
        _column = column;
        _entity = entity;
        _denseIndex = denseIndex;
        _structuralVersion = structuralVersion;
        _disposed = false;
    }

    /// <summary>A mutable reference to the component value.</summary>
    public ref T Value => ref _value;

    /// <summary>Commits the write: bumps revisions, sets the signature bit, and marks the component dirty.</summary>
    /// <exception cref="InvalidOperationException">
    /// The component column changed structurally while the scope was open, so the write is rejected and
    /// no revision or change record is produced.
    /// </exception>
    /// <remarks>Disposal is idempotent: a second call after a successful commit changes nothing.</remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _column.ThrowIfScopeIsStale(_entity, _denseIndex, _structuralVersion);
        _world.CommitWrite(_column, _entity);
    }
}
