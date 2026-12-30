using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>One of the answers of a <see cref="ChoiceRuleField"/>.</summary>
public sealed record RuleChoice(int Value, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>A rule picked from a few named answers.</summary>
public sealed class ChoiceRuleField : RuleField
{
    internal ChoiceRuleField(RuleSpec spec, IReadOnlyList<RuleChoice> choices)
        : base(spec)
    {
        Choices = choices;
    }

    /// <summary>The answers.</summary>
    public IReadOnlyList<RuleChoice> Choices { get; }

    /// <summary>The answer in the draft.</summary>
    public RuleChoice? Selected
    {
        get => Choices.FirstOrDefault(choice => choice.Value == Value);
        set
        {
            if (value is not null)
            {
                Value = value.Value;
            }
        }
    }

    internal override void Load(GameRules rules)
    {
        base.Load(rules);
        OnPropertyChanged(nameof(Selected));
    }
}
