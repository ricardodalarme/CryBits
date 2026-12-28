using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// The type-erased save surface of one saved component column: the component written as a named, versioned
/// section and read back.
/// </summary>
public interface ISavedComponentColumn
{
    /// <summary>The component name the section is stored under.</summary>
    string Name { get; }

    /// <summary>The stable component identity.</summary>
    ushort Id { get; }

    /// <summary>The section of one entity, or <see langword="null"/> when it has no such component.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to capture.</param>
    /// <param name="scope">The content and tick to write against.</param>
    /// <returns>The same instance for as long as what would be written stays the same.</returns>
    ModuleSaveSection? Capture(World world, EntityHandle handle, in SaveScope scope);

    /// <summary>Restores the component of one entity from a section, replacing the one it already has.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity to restore onto.</param>
    /// <param name="scope">The content and tick to read against.</param>
    /// <param name="section">The saved section.</param>
    /// <returns><see langword="false"/> when the section is unreadable or from a newer version.</returns>
    bool TryRestore(World world, EntityHandle handle, in SaveScope scope, ModuleSaveSection section);
}

internal sealed class SavedComponentColumn<T> : ISavedComponentColumn
    where T : unmanaged
{
    private readonly ComponentColumn<T> _column;
    private readonly int _version;
    private readonly SaveFormat<T> _format;
    private readonly Func<int, string, string>? _upgrade;

    // What was last written for each entity slot, so an unchanged component is not written again every tick.
    private readonly Dictionary<uint, Written> _written = [];

    public SavedComponentColumn(string name, ComponentColumn<T> column)
    {
        Name = name;
        _column = column;
        _version = typeof(T).GetCustomAttribute<ComponentAttribute>()?.Version ?? 1;
        _upgrade = typeof(T)
            .GetMethod(nameof(ISaveUpgrade<>.Upgrade), [typeof(int), typeof(string)])
            ?.CreateDelegate<Func<int, string, string>>();
        _format = typeof(T)
            .GetInterfaces()
            .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISavedForm<>))
            ? (SaveFormat<T>)Activator.CreateInstance(typeof(FormFormat<>).MakeGenericType(typeof(T)))!
            : new JsonFormat<T>();
    }

    public string Name { get; }

    public ushort Id => _column.Id;

    public ModuleSaveSection? Capture(World world, EntityHandle handle, in SaveScope scope)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!_column.Has(handle))
        {
            return null;
        }

        ref readonly var value = ref _column.Read(handle);
        if (!_written.TryGetValue(handle.Index, out var written))
        {
            _written.Add(handle.Index, written = new Written());
        }

        if (
            written.Section is not null
            && !written.ChangesWithTime
            && written.Handle == handle
            && written.Revision == scope.Content.Revision
            && Bytes(in written.Value).SequenceEqual(Bytes(in value))
        )
        {
            return written.Section;
        }

        var data = _format.Write(in value, in scope, out written.ChangesWithTime);
        if (written.Section is null || !string.Equals(written.Section.Data, data, StringComparison.Ordinal))
        {
            written.Section = new ModuleSaveSection(Name, _version, data);
        }

        written.Handle = handle;
        written.Revision = scope.Content.Revision;
        written.Value = value;
        return written.Section;
    }

    public bool TryRestore(World world, EntityHandle handle, in SaveScope scope, ModuleSaveSection section)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(section);
        if (section.Version > _version || (section.Version < _version && _upgrade is null))
        {
            return false;
        }

        T value;
        try
        {
            var data = section.Data;
            for (var version = section.Version; version < _version; version++)
            {
                data = _upgrade!(version, data);
            }

            value = _format.Read(data, _column.Has(handle) ? _column.Read(handle) : default, in scope);
        }
        catch (Exception exception)
            when (exception
                    is JsonException
                        or ArgumentException
                        or NotSupportedException
                        or InvalidOperationException
                        or FormatException
                        or KeyNotFoundException
            )
        {
            return false;
        }

        if (!_column.Has(handle))
        {
            return world.Add(handle, value);
        }

        using var write = world.Write<T>(handle);
        write.Value = value;
        return true;
    }

    private static ReadOnlySpan<byte> Bytes(ref readonly T value) =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value));

    private sealed class Written
    {
        public EntityHandle Handle;
        public ContentRevision Revision;
        public T Value;
        public ModuleSaveSection? Section;
        public bool ChangesWithTime;
    }
}

internal abstract class SaveFormat<T>
    where T : unmanaged
{
    public abstract string Write(in T value, in SaveScope scope, out bool changesWithTime);

    public abstract T Read(string data, T current, in SaveScope scope);
}

/// <summary>The component stored field by field, with every time as ticks left.</summary>
internal sealed class JsonFormat<T> : SaveFormat<T>
    where T : unmanaged
{
    private readonly ModuleData _data = new();

    public override string Write(in T value, in SaveScope scope, out bool changesWithTime)
    {
        var text = Encoding.UTF8.GetString(_data.Write(in value, scope.Now));
        changesWithTime = _data.CountingDown;
        return text;
    }

    public override T Read(string data, T current, in SaveScope scope) =>
        _data.TryRead<T>(Encoding.UTF8.GetBytes(data), scope.Now, out var value)
            ? value
            : throw new JsonException($"The saved text is not a {typeof(T).Name}.");
}

/// <summary>A component that writes itself.</summary>
internal sealed class FormFormat<T> : SaveFormat<T>
    where T : unmanaged, ISavedForm<T>
{
    public override string Write(in T value, in SaveScope scope, out bool changesWithTime)
    {
        changesWithTime = T.ChangesWithTime(in value);
        return T.Save(in value, in scope);
    }

    public override T Read(string data, T current, in SaveScope scope) => T.Load(data, current, in scope);
}
