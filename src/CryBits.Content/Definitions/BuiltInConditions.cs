using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>Checks the character's level against <see cref="Value"/>.</summary>
public sealed record LevelCondition(int Value = 1, ComparisonOperator Operator = ComparisonOperator.GreaterOrEqual)
    : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.Level;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe() =>
        $"Level {DescribeOperator(Operator)} {Value.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>Checks whether the character belongs to <see cref="ClassId"/>.</summary>
public sealed record ClassCondition(ContentId<ClassDefinition> ClassId) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.Class;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe() => $"Class is {ClassId.Value}";

    /// <inheritdoc />
    public override string Describe(ContentSnapshot content) =>
        content.Definitions.Classes.TryGet(ClassId, out var character)
            ? $"Class is {content.Localization.Get(character.Name)}"
            : Describe();
}

/// <summary>Checks one of the character's stats or attributes.</summary>
public sealed record StatCondition(
    string StatKey,
    int Value,
    ComparisonOperator Operator = ComparisonOperator.GreaterOrEqual
) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.Stat;

    /// <inheritdoc />
    public override string Describe() =>
        $"Stat '{StatKey}' {DescribeOperator(Operator)} {Value.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>Checks a character's vital pool percentage (0..100).</summary>
public sealed record VitalPercentCondition(
    VitalKind Vital,
    int Percent = 50,
    ComparisonOperator Operator = ComparisonOperator.GreaterOrEqual
) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.VitalPercent;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe() =>
        $"{Vital} {DescribeOperator(Operator)} {Percent.ToString(CultureInfo.InvariantCulture)}%";
}

/// <summary>Checks whether the character carries at least <see cref="Amount"/> of <see cref="Item"/>.</summary>
public sealed record HasItemCondition(ContentId<ItemDefinition> Item, int Amount = 1) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.HasItem;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe(ContentSnapshot content) =>
        content.Definitions.Items.TryGet(Item, out var item)
            ? $"Has {Amount.ToString(CultureInfo.InvariantCulture)}x {content.Localization.Get(item.Name)}"
            : Describe();

    /// <inheritdoc />
    public override string Describe() => $"Has {Amount.ToString(CultureInfo.InvariantCulture)}x item {Item.Value}";
}

/// <summary>Checks whether the character currently has <see cref="Item"/> equipped.</summary>
public sealed record ItemEquippedCondition(ContentId<ItemDefinition> Item) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.ItemEquipped;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe(ContentSnapshot content) =>
        content.Definitions.Items.TryGet(Item, out var item)
            ? $"{content.Localization.Get(item.Name)} is equipped"
            : Describe();

    /// <inheritdoc />
    public override string Describe() => $"Item {Item.Value} is equipped";
}

/// <summary>Checks whether the character has at least <see cref="Slots"/> empty inventory slots.</summary>
public sealed record FreeBagSlotsCondition(int Slots = 1) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.FreeBagSlots;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe() =>
        $"Has at least {Slots.ToString(CultureInfo.InvariantCulture)} free bag slot(s)";
}

/// <summary>Checks whether a quest is in <see cref="State"/>.</summary>
public sealed record QuestStateCondition(ContentId<QuestDefinition> Quest, QuestState State = QuestState.Done)
    : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.QuestState;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe(ContentSnapshot content) =>
        content.Definitions.Get<QuestDefinition>().TryGet(Quest, out var quest)
            ? $"Quest {content.Localization.Get(quest.Name)} is {State}"
            : Describe();

    /// <inheritdoc />
    public override string Describe() => $"Quest {Quest.Value} is {State}";
}

/// <summary>
/// Compares a character or world variable (or switch, where true=1 and false=0) against
/// <see cref="Value"/> or against another variable named by <see cref="OtherKey"/>.
/// </summary>
public sealed record VariableCondition(
    string Key,
    VariableScope Scope = VariableScope.Character,
    ComparisonOperator Operator = ComparisonOperator.Equal,
    long Value = 1,
    string? OtherKey = null,
    VariableScope? OtherScope = null
) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.Variable;

    /// <inheritdoc />
    public override string Describe()
    {
        var lhs = Scope == VariableScope.World ? $"world.{Key}" : Key;
        var rhs = OtherKey is not null
            ? ((OtherScope ?? Scope) == VariableScope.World ? $"world.{OtherKey}" : OtherKey)
            : Value.ToString(CultureInfo.InvariantCulture);
        return $"Variable '{lhs}' {DescribeOperator(Operator)} {rhs}";
    }
}

/// <summary>Checks whether the character is currently on <see cref="Map"/>.</summary>
public sealed record MapCondition(MapId Map) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.Map;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe(ContentSnapshot content) =>
        content.Maps.TryGet(Map, out var map) ? $"On map {content.Localization.Get(map.Definition.Name)}" : Describe();

    /// <inheritdoc />
    public override string Describe() => $"On map {Map.Value}";
}

/// <summary>Checks the number of members in the character's party (1 when solo).</summary>
public sealed record PartySizeCondition(int Size = 2, ComparisonOperator Operator = ComparisonOperator.GreaterOrEqual)
    : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.PartySize;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe() =>
        $"Party size {DescribeOperator(Operator)} {Size.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>Passes with a deterministic seeded <see cref="Percent"/> (0..100) probability.</summary>
public sealed record ChanceCondition(int Percent = 50) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.Chance;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe() => $"{Percent.ToString(CultureInfo.InvariantCulture)}% chance";
}

/// <summary>Evaluates an integer <see cref="Formulas.Formula"/> and passes when the result is non-zero.</summary>
public sealed record FormulaCondition(string Expression) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.Formula;

    /// <inheritdoc />
    public override string Describe() => $"Formula ({Expression}) holds";
}

/// <summary>Checks whether the character currently has an active status effect with at least <see cref="MinStacks"/> stacks.</summary>
/// <param name="Status">The status key to check (or empty when checking by <paramref name="Category"/>).</param>
/// <param name="MinStacks">Minimum stack count required; defaults to 1.</param>
/// <param name="Category">Optional status category to match when <paramref name="Status"/> is empty.</param>
public sealed record HasStatusCondition(
    string Status = "",
    int MinStacks = 1,
    StatusCategory Category = StatusCategory.None
) : Condition
{
    /// <inheritdoc />
    public override string Type => ConditionTypes.HasStatus;

    /// <inheritdoc />
    public override bool ReadsVariables => false;

    /// <inheritdoc />
    public override string Describe()
    {
        var label = !string.IsNullOrWhiteSpace(Status) ? $"status '{Status}'" : $"any {Category} status";
        return MinStacks > 1 ? $"Has {label} (x{MinStacks.ToString(CultureInfo.InvariantCulture)}+)" : $"Has {label}";
    }
}

/// <summary>Passes only when every child condition passes.</summary>
public sealed record AllCondition(ImmutableArray<Condition> Conditions) : Condition
{
    /// <summary>The conditions, never a default array.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Conditions);

    /// <inheritdoc />
    public override string Type => ConditionTypes.All;

    /// <inheritdoc />
    public override bool ReadsVariables => Conditions.Any(static condition => condition.ReadsVariables);

    /// <inheritdoc />
    public override string Describe() =>
        Conditions.IsDefaultOrEmpty ? "Always" : string.Join(" and ", Conditions.Select(static c => c.Describe()));
}

/// <summary>Passes when at least one child condition passes.</summary>
public sealed record AnyCondition(ImmutableArray<Condition> Conditions) : Condition
{
    /// <summary>The conditions, never a default array.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Conditions);

    /// <inheritdoc />
    public override string Type => ConditionTypes.Any;

    /// <inheritdoc />
    public override bool ReadsVariables => Conditions.Any(static condition => condition.ReadsVariables);

    /// <inheritdoc />
    public override string Describe() =>
        Conditions.IsDefaultOrEmpty ? "Never" : string.Join(" or ", Conditions.Select(static c => c.Describe()));
}

/// <summary>Passes only when no child condition passes.</summary>
public sealed record NoneCondition(ImmutableArray<Condition> Conditions) : Condition
{
    /// <summary>The conditions, never a default array.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = ContentArrays.Normalize(Conditions);

    /// <inheritdoc />
    public override string Type => ConditionTypes.None;

    /// <inheritdoc />
    public override bool ReadsVariables => Conditions.Any(static condition => condition.ReadsVariables);

    /// <inheritdoc />
    public override string Describe() =>
        Conditions.IsDefaultOrEmpty
            ? "Always"
            : $"Not ({string.Join(" or ", Conditions.Select(static c => c.Describe()))})";
}
