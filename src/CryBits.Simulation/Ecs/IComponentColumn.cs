using System.Buffers;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// The non-generic view of a component column, used by the registry and by systems that must act on
/// every component of an entity without knowing its type.
/// </summary>
/// <remarks>
/// <para>
/// The interface deliberately exposes no value accessor and no mutator. Component values can only be
/// read through <see cref="ComponentColumn{T}.Read"/> and written through a scoped writer, and every
/// structural change goes through <see cref="World"/>.
/// </para>
/// <para>
/// The assembly-internal <see cref="IComponentColumnMutator"/> carries the teardown operations that
/// <see cref="ComponentRegistry"/> needs; it is not part of the public surface.
/// </para>
/// </remarks>
public interface IComponentColumn
{
    /// <summary>The stable component identity.</summary>
    ushort Id { get; }

    /// <summary>The component struct type stored by the column.</summary>
    Type ComponentType { get; }

    /// <summary>Which clients receive the component.</summary>
    Audience SeenBy { get; }

    /// <summary>Whether a player's character has it from the moment it enters the world.</summary>
    bool EveryPlayer { get; }

    /// <summary>Writes the bytes a client reads the component from.</summary>
    /// <exception cref="InvalidOperationException">The entity does not own the component.</exception>
    void WriteBytes(EntityHandle handle, IBufferWriter<byte> writer);

    /// <summary>Gives an entity the component with its default value.</summary>
    void AddDefault(World world, EntityHandle handle);

    /// <summary>The number of entities that currently own the component.</summary>
    int Count { get; }

    /// <summary>Determines whether a live handle owns the component.</summary>
    /// <param name="handle">The entity handle to test.</param>
    /// <returns><see langword="true"/> when the component is present for that handle.</returns>
    bool Has(EntityHandle handle);

    /// <summary>Gets the last revision written for an entity's component.</summary>
    /// <param name="handle">The entity handle to inspect.</param>
    /// <returns>The revision, or zero when the component is absent.</returns>
    ulong Revision(EntityHandle handle);
}

/// <summary>
/// The assembly-internal mutation surface of a component column, used only for world teardown.
/// </summary>
/// <remarks>
/// Keeping these operations off <see cref="IComponentColumn"/> means a caller cannot remove or clear
/// component data through a registry lookup and bypass signature, revision, and change tracking.
/// </remarks>
internal interface IComponentColumnMutator
{
    /// <summary>Removes the component from an entity without updating the entity signature.</summary>
    /// <param name="handle">The entity handle to remove from.</param>
    /// <returns><see langword="true"/> when the component was present and has been removed.</returns>
    bool RemoveOwner(EntityHandle handle);

    /// <summary>Removes every value from the column.</summary>
    void ClearOwners();

    void CopyTo(EntityHandle from, World target, EntityHandle to);
}
