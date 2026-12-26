using System.Text.RegularExpressions;

namespace CryBits.Contracts.Modules;

/// <summary>One namespace of names, filled by modules and checked as it fills.</summary>
internal sealed partial class Registry(string kind)
{
    private readonly Dictionary<string, (Type Type, string Module, ushort? Fixed)> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, string> _byType = [];

    public void Add(string name, Type type, Type? module, ushort? number = null)
    {
        var owner = module?.Name ?? "(program)";
        CheckName(kind, name, module);

        if (_byName.TryGetValue(name, out var other))
        {
            throw new ModuleException($"{owner}: {kind} name '{name}' is already used by {other.Module}.");
        }

        if (_byType.TryGetValue(type, out var existing))
        {
            throw new ModuleException(
                $"{owner}: {type.Name} is already registered as {kind} '{existing}' by {_byName[existing].Module}.");
        }

        if (number is not null && _byName.Values.FirstOrDefault(e => e.Fixed == number) is { Type: not null } taken)
        {
            throw new ModuleException($"{owner}: {kind} number {number} is already used by {taken.Module}.");
        }

        _byName.Add(name, (type, owner, number));
        _byType.Add(type, name);
    }

    public static void CheckName(string kind, string name, Type? module)
    {
        var owner = module?.Name ?? "(program)";
        if (!NamePattern().IsMatch(name))
        {
            throw new ModuleException($"{owner}: {kind} name '{name}' must look like 'mygame.thing', lowercase.");
        }

        if (!IsEngine(module) && (name.StartsWith("rpg.", StringComparison.Ordinal) || name.StartsWith("crybits.", StringComparison.Ordinal)))
        {
            throw new ModuleException(
                $"{owner}: {kind} name '{name}' uses a prefix reserved for the engine. Use your game's name instead.");
        }
    }

    public static bool IsEngine(Type? module) =>
        module?.Assembly.GetName().Name?.StartsWith("CryBits.", StringComparison.Ordinal) ?? false;

    /// <summary>
    /// Fixed numbers stay; the rest follow the highest of them and of the reserved range: the engine's first,
    /// so a module never moves an engine number, then in name order.
    /// </summary>
    public (string Name, Type Type, ushort Number)[] Freeze(ushort reserved = 0)
    {
        var next = Math.Max(reserved, _byName.Values.Max(e => e.Fixed) ?? 0);
        return
        [
            .. _byName.OrderBy(e => e.Key.StartsWith("rpg.", StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(e => e.Key, StringComparer.Ordinal)
                .Select(e => (e.Key, e.Value.Type, e.Value.Fixed ?? checked(++next)))
                .OrderBy(e => e.Item3),
        ];
    }

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)+$")]
    private static partial Regex NamePattern();
}
