using CryBits.Content.Maps;
using CryBits.Client.Interface;
using CryBits.Core.Ids;

namespace CryBits.Client;

/// <summary>Tells the player when they walk into, or out of, a place where players can hurt them, and tracks combat state.</summary>
public sealed partial class ClientScreens
{
    private bool _inDanger;
    private long _combatUntilMs;

    /// <summary>Gets whether the local player recently gave or took a hit and is still in combat.</summary>
    public bool InCombat => CombatSecondsLeft > 0;

    /// <summary>Gets the whole seconds remaining until the local player leaves combat, or zero when out of combat.</summary>
    public int CombatSecondsLeft
    {
        get
        {
            var remainingMs = _combatUntilMs - Environment.TickCount64;
            return remainingMs > 0 ? (int)((remainingMs + 999) / 1000) : 0;
        }
    }

    /// <summary>Marks the local player as in combat for the game's configured combat duration.</summary>
    internal void RecordCombat(EntityKey other)
    {
        var rules = Content.Rules.FairPlay;
        var seconds = _world.TryGet(other, out var entity) && entity.Profile is not null ? rules.PlayerCombatSeconds : rules.CombatSeconds;
        if (seconds <= 0)
        {
            return;
        }

        _combatUntilMs = Math.Max(_combatUntilMs, Environment.TickCount64 + (seconds * 1000L));
        Bindings.Changed();
    }

    /// <summary>Clears the local player's combat timer (for example on death or disconnect).</summary>
    internal void ClearCombat()
    {
        if (_combatUntilMs == 0)
        {
            return;
        }

        _combatUntilMs = 0;
        Bindings.Changed();
    }

    private void BindFight(InterfaceBindings b)
    {
        b.Flags["player.in_combat"] = () => InCombat;
        b.Values["player.combat_seconds"] = () => CombatSecondsLeft is > 0 and var left
            ? Format("ui.fight.in_combat", "In combat ({0}s)", left)
            : _inDanger ? Local("ui.fight.danger_zone", "Danger zone") : string.Empty;
    }

    /// <summary>Announces a change between a dangerous and a safe place. A game without player combat shows nothing.</summary>
    /// <param name="map">The map the player is on, or <see langword="null"/> while none is loaded.</param>
    public void WatchDanger(MapContent? map)
    {
        if (map is null || Player is not { } self)
        {
            return;
        }

        var definition = map.Definition;
        var danger = definition.FightRule == MapFightRule.Free
            || (definition.FightRule == MapFightRule.Game && Content.Rules.FairPlay.PlayersCanFight);
        foreach (MapArea area in definition.Areas)
        {
            if (danger && area.Kind == MapAreaKind.Safe && area.Rect.Contains(self.Position.World))
            {
                danger = false;
            }
        }

        if (danger == _inDanger)
        {
            return;
        }

        _inDanger = danger;
        var text = danger
            ? Local("ui.fight.danger", "Danger: players can attack you here")
            : Local("ui.fight.safe", "Safe area");
        Log(text);
        Announce(text);
    }
}
