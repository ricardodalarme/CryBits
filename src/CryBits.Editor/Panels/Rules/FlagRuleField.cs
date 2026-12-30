using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>A yes or no rule; its <see cref="RuleField.Value"/> is 1 or 0.</summary>
public sealed class FlagRuleField : RuleField
{
    internal FlagRuleField(RuleSpec spec)
        : base(spec) { }

    /// <summary>Whether the rule is on.</summary>
    public bool IsOn
    {
        get => Value == 1;
        set => Value = value ? 1 : 0;
    }

    internal override void Load(GameRules rules)
    {
        base.Load(rules);
        OnPropertyChanged(nameof(IsOn));
    }
}
