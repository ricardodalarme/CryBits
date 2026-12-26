using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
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
    /// <param name="now">The current tick.</param>
    /// <param name="data">The serialized component payload when present.</param>
    /// <returns><see langword="true"/> when the entity owns the component.</returns>
    bool TryCapture(World world, EntityHandle handle, Tick now, out string data);

    /// <summary>Restores the component of one entity from a section payload, replacing one it already has.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to restore onto.</param>
    /// <param name="now">The current tick.</param>
    /// <param name="data">The serialized component payload.</param>
    /// <returns><see langword="true"/> when the payload was readable and the component was added.</returns>
    bool TryRestore(World world, EntityHandle handle, Tick now, string data);
}

/// <summary>Captures and restores one saved component type as field-named JSON.</summary>
/// <typeparam name="T">The saved unmanaged component type.</typeparam>
internal sealed class SavedComponentColumn<T>(string name, ComponentColumn<T> column) : ISavedComponentColumn
    where T : unmanaged
{
    private readonly ModuleData _data = new();

    public string Name => name;

    public ushort Id => column.Id;

    public bool TryCapture(World world, EntityHandle handle, Tick now, out string data)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!column.Has(handle))
        {
            data = string.Empty;
            return false;
        }

        data = Encoding.UTF8.GetString(_data.Write(column.Read(handle), now));
        return true;
    }

    public bool TryRestore(World world, EntityHandle handle, Tick now, string data)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!_data.TryRead<T>(Encoding.UTF8.GetBytes(data), now, out var value))
        {
            return false;
        }

        if (!column.Has(handle))
        {
            return world.Add(handle, value);
        }

        using var write = world.Write<T>(handle);
        write.Value = value;
        return true;
    }
}
