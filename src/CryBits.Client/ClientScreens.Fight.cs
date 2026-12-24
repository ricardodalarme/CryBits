using CryBits.Content.Maps;
using CryBits.Client.Interface;

namespace CryBits.Client;

/// <summary>Tells the player when they walk into, or out of, a place where players can hurt them.</summary>
public sealed partial class ClientScreens
{
    private bool _inDanger;
    private void BindFight(InterfaceBindings b)
    {
        b.Flags["player.in_combat"] = () => _combat.InCombat;
        b.Values["player.combat_seconds"] = () => _combat.SecondsLeft is > 0 and var left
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
