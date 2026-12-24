using System.Globalization;
using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client;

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
public sealed partial class ClientScreens
{
    private const int CombatLogCapacity = 100;
    private const int CombatLogLines = 16;
    private readonly List<(bool Done, bool Taken, string Text)> _combatLog = [];
    private bool _combatLogOpen;
    private CombatLogFilter _combatLogFilter;

    /// <summary>Whether the combat log window is open.</summary>
    public bool CombatLogOpen
    {
        get => _combatLogOpen;
        set
        {
            if (_combatLogOpen != value)
            {
                _combatLogOpen = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>Which hits the combat log window shows.</summary>
    public CombatLogFilter CombatLogFilter
    {
        get => _combatLogFilter;
        set
        {
            _combatLogFilter = value;
            Bindings.Changed();
        }
    }

    /// <summary>The newest lines of the combat log that pass the filter, oldest first.</summary>
    /// <returns>The lines joined by newlines.</returns>
    public string CombatLogText()
    {
        var lines = _combatLog
            .Where(line => _combatLogFilter switch
            {
                CombatLogFilter.Done => line.Done,
                CombatLogFilter.Taken => line.Taken,
                _ => true,
            })
            .TakeLast(CombatLogLines)
            .Select(static line => line.Text)
            .ToArray();
        return lines.Length == 0 ? Local("ui.combat.empty", "Nothing has happened yet.") : string.Join('\n', lines);
    }

    /// <summary>One sentence about a hit, naming both sides and the reason for the number.</summary>
    private string HitLine(in ClientEvent raised)
    {
        var self = _player.Key;
        var attacker = raised.Subject == self ? Local("ui.combat.you", "You") : NameOf(raised.Subject);
        var target = raised.Target == self ? Local("ui.combat.you_target", "you") : NameOf(raised.Target);
        var amount = raised.Amount.ToString(CultureInfo.CurrentCulture);
        var line = (HitOutcome)raised.Detail switch
        {
            HitOutcome.Critical => Format("ui.combat.critical", "{0} > {1}: {2} (critical)", attacker, target, amount),
            HitOutcome.Miss => Format("ui.combat.miss", "{0} > {1}: missed", attacker, target),
            HitOutcome.Dodge => Format("ui.combat.dodge", "{0} > {1}: dodged", attacker, target),
            HitOutcome.Block => Format("ui.combat.block", "{0} > {1}: {2} (blocked part)", attacker, target, amount),
            HitOutcome.Immune => Format("ui.combat.immune", "{0} > {1}: immune", attacker, target),
            HitOutcome.Absorbed => Format(
                "ui.combat.absorbed", "{0} > {1}: stopped by a shield ({2})", attacker, target, raised.Price),
            HitOutcome.Heal => Format("ui.combat.heal", "{0} > {1}: healed {2}", attacker, target, amount),
            _ => Format("ui.combat.hit", "{0} > {1}: {2}", attacker, target, amount),
        };
        return raised.Price > 0 && (HitOutcome)raised.Detail != HitOutcome.Absorbed
            ? line + " " + Format("ui.combat.shield", "(shield took {0})", raised.Price)
            : line;
    }

    private void RecordHitLine(in ClientEvent raised)
    {
        var self = _player.Key;
        _combatLog.Add((raised.Subject == self, raised.Target == self, HitLine(raised)));
        if (_combatLog.Count > CombatLogCapacity)
        {
            _combatLog.RemoveAt(0);
        }

        Bindings.Changed();
    }

    private void BindCombatLog(InterfaceBindings b)
    {
        b.Flags["window.combat_log"] = () => CombatLogOpen;
        b.Values["combat.log"] = CombatLogText;
        b.Values["combat.log.title"] = () => Local("ui.combat.title", "Combat log");
        b.Values["combat.log.hint"] = () => Local("ui.combat.close_hint", "Press L to close.");
        b.Values["combat.log.filter"] = () => CombatLogFilter switch
        {
            CombatLogFilter.Done => Local("ui.combat.filter_done", "Show: my hits"),
            CombatLogFilter.Taken => Local("ui.combat.filter_taken", "Show: hits on me"),
            _ => Local("ui.combat.filter_all", "Show: all"),
        };
        b.Values["combat.log.numbers"] = () => _options.HideSmallNumbers
            ? Local("ui.combat.numbers_big", "Small numbers: hidden")
            : Local("ui.combat.numbers_all", "Small numbers: shown");
        b.Actions["rpg.toggle_combat_log"] = () => CombatLogOpen = !CombatLogOpen;
        b.Actions["rpg.close_combat_log"] = () => CombatLogOpen = false;
        b.Actions["rpg.combat_log_filter"] = () => CombatLogFilter = (CombatLogFilter)(((int)CombatLogFilter + 1) % 3);
        b.Actions["rpg.combat_small_numbers"] = ToggleSmallNumbers;
    }
}
