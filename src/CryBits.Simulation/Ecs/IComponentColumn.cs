using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// The non-generic view of a component column, used by the registry and by systems that must act on
/// every component of an entity without knowing its type.
/// </summary>
/// <remarks>
/// The interface deliberately exposes no value accessor. Component values can only be read through
/// <see cref="ComponentColumn{T}.Read"/> and written through a scoped writer.
/// </remarks>
public interface IComponentColumn
{
    /// <summary>The stable component identity.</summary>
    ushort Id { get; }

    /// <summary>The component struct type stored by the column.</summary>
    Type ComponentType { get; }

    /// <summary>The number of entities that currently own the component.</summary>
    int Count { get; }

    /// <summary>Determines whether a live handle owns the component.</summary>
    /// <param name="handle">The entity handle to test.</param>
    /// <returns><see langword="true"/> when the component is present for that handle.</returns>
    bool Has(EntityHandle handle);

    /// <summary>Removes the component from an entity.</summary>
    /// <param name="handle">The entity handle to remove from.</param>
    /// <returns><see langword="true"/> when the component was present and has been removed.</returns>
    bool Remove(EntityHandle handle);

    /// <summary>Gets the last revision written for an entity's component.</summary>
    /// <param name="handle">The entity handle to inspect.</param>
    /// <returns>The revision, or zero when the component is absent.</returns>
    ulong Revision(EntityHandle handle);

    /// <summary>Removes every value while keeping the allocated capacity.</summary>
    void Clear();
}
