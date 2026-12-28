using System.Collections.Immutable;

namespace CryBits.Contracts.Modules;

/// <summary>The registered names of one kind and the number each has on the wire and in saves.</summary>
public sealed class NameTable
{
    private readonly Dictionary<Type, ushort> _numbers;
    private readonly Dictionary<ushort, string> _names;
    private readonly string _kind;

    internal NameTable(string kind, IReadOnlyCollection<(string Name, Type Type, ushort Number)> entries)
    {
        _kind = kind;
        var ordered = entries.OrderBy(e => e.Number).ToArray();
        Names = [.. ordered.Select(e => e.Name)];
        Types = [.. ordered.Select(e => e.Type)];
        _numbers = entries.ToDictionary(e => e.Type, e => e.Number);
        _names = entries.ToDictionary(e => e.Number, e => e.Name);
    }

    /// <summary>Every name, in number order.</summary>
    public ImmutableArray<string> Names { get; }

    /// <summary>Every registered type, in number order.</summary>
    public IReadOnlyList<Type> Types { get; }

    /// <summary>Whether a type was registered.</summary>
    public bool Contains(Type type) => _numbers.ContainsKey(type);

    /// <summary>The name of a registered type, or <see langword="null"/>.</summary>
    public string? NameOf(Type type) => _numbers.TryGetValue(type, out var number) ? _names[number] : null;

    /// <summary>The number of a registered type.</summary>
    /// <exception cref="KeyNotFoundException">The type is not registered.</exception>
    public ushort NumberOf<T>() =>
        _numbers.TryGetValue(typeof(T), out var number)
            ? number
            : throw new KeyNotFoundException($"{typeof(T).Name} is not a registered {_kind}.");
}
