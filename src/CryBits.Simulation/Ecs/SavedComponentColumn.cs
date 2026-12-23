using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using System.Text;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// The type-erased save surface of one saved component column.
/// </summary>
/// <remarks>
/// The component registry exposes these accessors so snapshot extraction and character spawning can
/// capture and restore a module component without knowing its type. The payload is the component's
/// field-named JSON object from <see cref="ModuleData"/>.
/// </remarks>
public interface ISavedComponentColumn
{
    /// <summary>The component name the section is stored under.</summary>
    string Name { get; }

    /// <summary>The stable component identity.</summary>
    ushort Id { get; }

    /// <summary>Captures the component of one entity, when it is present.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to capture.</param>
    /// <param name="data">The serialized component payload when present.</param>
    /// <returns><see langword="true"/> when the entity owns the component.</returns>
    bool TryCapture(World world, EntityHandle handle, out string data);

    /// <summary>Restores the component of one entity from a section payload.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to restore onto.</param>
    /// <param name="data">The serialized component payload.</param>
    /// <returns><see langword="true"/> when the payload was readable and the component was added.</returns>
    bool TryRestore(World world, EntityHandle handle, string data);
}

/// <summary>Captures and restores one saved component type as field-named JSON.</summary>
/// <typeparam name="T">The saved unmanaged component type.</typeparam>
internal sealed class SavedComponentColumn<T>(string name, ComponentColumn<T> column) : ISavedComponentColumn
    where T : unmanaged
{
    public string Name => name;

    public ushort Id => column.Id;

    public bool TryCapture(World world, EntityHandle handle, out string data)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!column.Has(handle))
        {
            data = string.Empty;
            return false;
        }

        data = Encoding.UTF8.GetString(ModuleData.Write(column.Read(handle)));
        return true;
    }

    public bool TryRestore(World world, EntityHandle handle, string data)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!ModuleData.TryRead<T>(Encoding.UTF8.GetBytes(data), out var value))
        {
            return false;
        }

        return world.Add(handle, value);
    }
}
