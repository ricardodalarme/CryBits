using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;

namespace CryBits.Client.Combat;

/// <summary>Which hits the combat log shows.</summary>
public enum CombatLogFilter
{
    /// <summary>Every hit this player saw.</summary>
    All = 0,

    /// <summary>Only what the player did to others.</summary>
    Done = 1,

    /// <summary>Only what was done to the player.</summary>
    Taken = 2,
}

/// <summary>The combat log window: who hit whom, for how much, and why the number is what it is.</summary>
public sealed class CombatLogWindow(ScreenContext context) : ClientWindow(context)
{
    private const int Capacity = 100;
    private const int VisibleLines = 16;
    private readonly List<(bool Done, bool Taken, string Text)> _lines = [];
    private CombatLogFilter _filter;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.CombatLog;

    /// <summary>Which hits the window shows.</summary>
    public CombatLogFilter Filter
    {
        get => _filter;
        set
        {
            _filter = value;
            Context.Changed();
        }
    }

    /// <summary>The newest lines that pass the filter, oldest first, joined by newlines.</summary>
    public string Text()
    {
        var lines = _lines
            .Where(line =>
                _filter switch
                {
                    CombatLogFilter.Done => line.Done,
                    CombatLogFilter.Taken => line.Taken,
                    _ => true,
                }
            )
            .TakeLast(VisibleLines)
            .Select(static line => line.Text)
            .ToArray();
        return lines.Length == 0
            ? Context.Texts.Local("ui.combat.empty", "Nothing has happened yet.")
            : string.Join('\n', lines);
    }

    /// <inheritdoc />
    public override void Reset()
    {
        base.Reset();
        _lines.Clear();
        _filter = CombatLogFilter.All;
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised is not DamageRaised damage)
        {
            return;
        }

        var self = Context.Player.Key;
        _lines.Add((damage.Subject == self, damage.Target == self, HitText.Of(Context, damage)));
        if (_lines.Count > Capacity)
        {
            _lines.RemoveAt(0);
        }

        Context.Changed();
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        var texts = Context.Texts;
        bindings.Flags["window.combat_log"] = () => IsOpen;
        bindings.Values["combat.log"] = Text;
        bindings.Values["combat.log.title"] = () => texts.Local("ui.combat.title", "Combat log");
        bindings.Values["combat.log.hint"] = () => texts.Local("ui.combat.close_hint", "Press L to close.");
        bindings.Values["combat.log.filter"] = () =>
            Filter switch
            {
                CombatLogFilter.Done => texts.Local("ui.combat.filter_done", "Show: my hits"),
                CombatLogFilter.Taken => texts.Local("ui.combat.filter_taken", "Show: hits on me"),
                _ => texts.Local("ui.combat.filter_all", "Show: all"),
            };
        bindings.Values["combat.log.numbers"] = () =>
            Context.Options.Current.HideSmallNumbers
                ? texts.Local("ui.combat.numbers_big", "Small numbers: hidden")
                : texts.Local("ui.combat.numbers_all", "Small numbers: shown");
        bindings.Actions["rpg.toggle_combat_log"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_combat_log"] = () => IsOpen = false;
        bindings.Actions["rpg.combat_log_filter"] = () => Filter = (CombatLogFilter)(((int)Filter + 1) % 3);
        bindings.Actions["rpg.combat_small_numbers"] = () =>
            Context.Options.Apply(
                Context.Options.Current with
                {
                    HideSmallNumbers = !Context.Options.Current.HideSmallNumbers,
                }
            );
    }
}
