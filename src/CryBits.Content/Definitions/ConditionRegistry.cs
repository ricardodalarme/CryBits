using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace CryBits.Content.Definitions;

/// <summary>
/// An open, immutable lookup between JSON condition discriminator names and condition record types.
/// </summary>
public sealed partial class ConditionRegistry
{
    private static readonly ConditionRegistry BuiltInRegistry = CreateBuiltIn();

    private readonly Dictionary<string, Type> _byName;
    private readonly Dictionary<Type, string> _byType;
    private readonly ImmutableArray<string> _names;

    private ConditionRegistry(Dictionary<string, Type> byName, Dictionary<Type, string> byType)
    {
        _byName = byName;
        _byType = byType;
        var names = new string[byName.Count];
        byName.Keys.CopyTo(names, 0);
        Array.Sort(names, StringComparer.Ordinal);
        _names = [.. names];
    }

    /// <summary>The registry holding every built-in condition kind.</summary>
    public static ConditionRegistry BuiltIn => BuiltInRegistry;

    /// <summary>The number of registered condition kinds.</summary>
    public int Count => _byName.Count;

    /// <summary>Every registered discriminator name in ascending ordinal order.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>Creates an empty registry.</summary>
    public static ConditionRegistry CreateEmpty() =>
        new(new Dictionary<string, Type>(StringComparer.Ordinal), []);

    /// <summary>Gets whether a discriminator name is registered.</summary>
    public bool Contains(string name) => _byName.ContainsKey(name);

    /// <summary>Resolves a discriminator name to its condition record type.</summary>
    public bool TryGetType(string name, [MaybeNullWhen(false)] out Type conditionType) =>
        _byName.TryGetValue(name, out conditionType!);

    /// <summary>Resolves a condition record type to its discriminator name.</summary>
    public bool TryGetName(Type conditionType, [MaybeNullWhen(false)] out string name) =>
        _byType.TryGetValue(conditionType, out name!);

    /// <summary>Returns a new registry that also maps <paramref name="name"/> to <typeparamref name="TCondition"/>.</summary>
    public ConditionRegistry Register<TCondition>(string name)
        where TCondition : Condition =>
        Register(name, typeof(TCondition));

    /// <summary>Returns a new registry that also maps <paramref name="name"/> to <paramref name="conditionType"/>.</summary>
    public ConditionRegistry Register(string name, Type conditionType)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(conditionType);

        if (!NamePattern().IsMatch(name))
        {
            throw new ArgumentException(
                $"The condition type name '{name}' must be lowercase identifiers separated by dots.",
                nameof(name));
        }

        if (!typeof(Condition).IsAssignableFrom(conditionType) || conditionType.IsAbstract || !conditionType.IsClass)
        {
            throw new ArgumentException(
                $"The type {conditionType.Name} must be a concrete record derived from Condition.",
                nameof(conditionType));
        }

        if (_byName.ContainsKey(name))
        {
            throw new ArgumentException($"The condition type name '{name}' is already registered.", nameof(name));
        }

        if (_byType.ContainsKey(conditionType))
        {
            throw new ArgumentException(
                $"The condition type {conditionType.Name} is already registered as '{_byType[conditionType]}'.",
                nameof(conditionType));
        }

        var byName = new Dictionary<string, Type>(_byName, StringComparer.Ordinal) { [name] = conditionType };
        var byType = new Dictionary<Type, string>(_byType) { [conditionType] = name };
        return new ConditionRegistry(byName, byType);
    }

    private static ConditionRegistry CreateBuiltIn() =>
        CreateEmpty()
            .Register<LevelCondition>(ConditionTypes.Level)
            .Register<ClassCondition>(ConditionTypes.Class)
            .Register<StatCondition>(ConditionTypes.Stat)
            .Register<VitalPercentCondition>(ConditionTypes.VitalPercent)
            .Register<HasItemCondition>(ConditionTypes.HasItem)
            .Register<ItemEquippedCondition>(ConditionTypes.ItemEquipped)
            .Register<FreeBagSlotsCondition>(ConditionTypes.FreeBagSlots)
            .Register<QuestStateCondition>(ConditionTypes.QuestState)
            .Register<VariableCondition>(ConditionTypes.Variable)
            .Register<MapCondition>(ConditionTypes.Map)
            .Register<PartySizeCondition>(ConditionTypes.PartySize)
            .Register<ChanceCondition>(ConditionTypes.Chance)
            .Register<FormulaCondition>(ConditionTypes.Formula)
            .Register<HasStatusCondition>(ConditionTypes.HasStatus)
            .Register<AllCondition>(ConditionTypes.All)
            .Register<AnyCondition>(ConditionTypes.Any)
            .Register<NoneCondition>(ConditionTypes.None);

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex NamePattern();
}
