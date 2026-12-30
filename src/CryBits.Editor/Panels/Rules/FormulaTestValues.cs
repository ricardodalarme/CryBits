using CryBits.Content.Definitions;
using CryBits.Content.Formulas;

namespace CryBits.Editor.Panels.Rules;

/// <summary>
/// What a damage formula reads while it is tried in the editor: the numbers the author typed, and a plain
/// stand-in for everything the tester does not ask for.
/// </summary>
internal sealed record FormulaTestValues
{
    private const int Attribute = 10;

    public required int BaseDamage { get; init; }

    public required int Level { get; init; }

    public required int Strength { get; init; }

    public required int TargetLevel { get; init; }

    public required int TargetEndurance { get; init; }

    public required int TargetAgility { get; init; }

    public required int PartySize { get; init; }

    public IReadOnlyList<VariableDefinition> Variables { get; init; } = [];

    /// <summary>Answers one name of the formula, as a <see cref="FormulaValueResolver"/>.</summary>
    public bool Resolve(ReadOnlySpan<char> name, out long value)
    {
        if (name.StartsWith("var.", StringComparison.Ordinal))
        {
            value = DefaultOf(VariableScope.Character, name["var.".Length..]);
            return true;
        }

        if (name.StartsWith("world.", StringComparison.Ordinal))
        {
            value = DefaultOf(VariableScope.World, name["world.".Length..]);
            return true;
        }

        long? found = name switch
        {
            "base" => BaseDamage,
            "level" => Level,
            "strength" or "attack" => Strength,
            "endurance" or "defense" or "intelligence" or "agility" or "will" => Attribute,
            "target.level" => TargetLevel,
            "target.endurance" or "target.defense" => TargetEndurance,
            "target.agility" => TargetAgility,
            "target.strength" or "target.attack" or "target.intelligence" or "target.will" => Attribute,
            "hp" or "max_hp" => 100 + (Level * 10),
            "mp" or "max_mp" => 50 + (Level * 5),
            "target.hp" or "target.max_hp" => 100 + (TargetLevel * 10),
            "target.mp" or "target.max_mp" => 50 + (TargetLevel * 5),
            "party.size" => PartySize,
            // What the server answers when there is no map and no clock.
            "map.monsters" or "tick" => 0,
            "day" => 1,
            "hertz" => 30,
            _ => null,
        };
        value = found ?? 0;
        return found is not null;
    }

    private long DefaultOf(VariableScope scope, ReadOnlySpan<char> key)
    {
        foreach (var variable in Variables)
        {
            if (variable.Scope == scope && key.SequenceEqual(variable.Key))
            {
                return variable.DefaultNumber;
            }
        }

        return 0;
    }
}
