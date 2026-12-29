using CryBits.Content.Rules;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Rules;

/// <summary>One number of the game rules.</summary>
public sealed class RuleField : ViewModelBase
{
    private readonly Func<GameRules, int> _read;
    private readonly Action<RuleField, int> _write;
    private int _value;

    internal RuleField(
        string group,
        string label,
        Func<GameRules, int> read,
        Func<GameRules, int, GameRules> write,
        Action<RuleField, Func<GameRules, int, GameRules>, int> apply
    )
    {
        Group = group;
        Label = label;
        _read = read;
        _write = (field, value) => apply(field, write, value);
    }

    /// <summary>The part of the game the number belongs to.</summary>
    public string Group { get; }

    /// <summary>What the number means.</summary>
    public string Label { get; }

    /// <summary>The number in the draft. Setting it stages an edit.</summary>
    public int Value
    {
        get => _value;
        set
        {
            if (value != _value)
            {
                _write(this, value);
            }
        }
    }

    internal void Load(GameRules rules)
    {
        _value = _read(rules);
        OnPropertyChanged(nameof(Value));
    }
}
