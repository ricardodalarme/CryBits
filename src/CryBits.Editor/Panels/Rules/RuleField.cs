using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>How one number of the rules is read, written and explained.</summary>
internal sealed record RuleSpec(
    string Label,
    Func<GameRules, int> Read,
    Func<GameRules, int, GameRules> Write,
    FormUnit Unit = FormUnit.None,
    string Hint = ""
);

/// <summary>Writes one number into the rules and stages the edit.</summary>
internal delegate void RuleWriter(RuleField field, Func<GameRules, int, GameRules> write, int value);

/// <summary>One number of the game rules.</summary>
public abstract class RuleField : ViewModelBase
{
    private readonly RuleSpec _spec;
    private RuleWriter _writer = static (_, _, _) => { };
    private int _value;

    internal RuleField(RuleSpec spec)
    {
        _spec = spec;
    }

    /// <summary>The smallest number the rule takes.</summary>
    public int Minimum { get; private set; } = int.MinValue;

    /// <summary>The largest number the rule takes.</summary>
    public int Maximum { get; private set; } = int.MaxValue;

    /// <summary>The part of the game the number belongs to.</summary>
    public string Group { get; private set; } = string.Empty;

    /// <summary>What the number means.</summary>
    public string Label => _spec.Label;

    /// <summary>What the number counts.</summary>
    public FormUnit Unit => _spec.Unit;

    /// <summary>What a special value does.</summary>
    public string Hint => _spec.Hint;

    /// <summary>Whether there is a <see cref="Hint"/>.</summary>
    public bool HasHint => Hint.Length > 0;

    /// <summary>The number in the draft. Setting it stages an edit.</summary>
    public int Value
    {
        get => _value;
        set
        {
            if (value != _value)
            {
                _writer(this, _spec.Write, value);
            }
        }
    }

    /// <inheritdoc />
    public override string ToString() => Label;

    /// <summary>Limits the number, so the field refuses what the rules would.</summary>
    internal RuleField Range(int minimum, int maximum = int.MaxValue)
    {
        (Minimum, Maximum) = (minimum, maximum);
        return this;
    }

    internal void Attach(string group, RuleWriter writer)
    {
        Group = group;
        _writer = writer;
    }

    internal virtual void Load(GameRules rules)
    {
        _value = _spec.Read(rules);
        OnPropertyChanged(nameof(Value));
    }
}
