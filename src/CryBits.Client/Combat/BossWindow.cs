using CryBits.Client.Screens;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Content.Definitions;
using CryBits.Rendering.Views;

namespace CryBits.Client.Combat;

/// <summary>The bar across the top of the screen while a boss near the player is fought.</summary>
public sealed class BossWindow(ScreenContext context) : ClientWindow(context)
{
    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        ScreenTexts texts = Context.Texts;
        bindings.Flags["boss.visible"] = () => Fought() is not null;
        bindings.Values["boss.name"] = () => Fought() is { } boss ? texts.Text(boss.Definition.Name) : string.Empty;
        bindings.Values["boss.health"] = () => Fought() is { } boss
            ? texts.Format("ui.hud.boss_health", "Health {0}/{1}", boss.Hp, boss.MaxHp)
            : string.Empty;
        bindings.Values["boss.phase"] = () => Fought() is { } boss && Phase(boss.Definition, boss.Hp, boss.MaxHp) is { Count: > 1 } phase
            ? texts.Format("ui.hud.boss_phase", "Phase {0} of {1}", phase.Number, phase.Count)
            : string.Empty;
        bindings.Percents["boss.health_percent"] = () => Fought() is { } boss
            ? Math.Clamp(100.0 * boss.Hp / boss.MaxHp, 0, 100)
            : 0;
    }

    // One phase more for each share of health a rule waits for.
    private static (int Number, int Count) Phase(NpcDefinition definition, int hp, int maxHp)
    {
        var marks = new HashSet<int>();
        var passed = new HashSet<int>();
        foreach (BehaviorRule rule in definition.Rules)
        {
            if (rule.When == BehaviorWhen.HealthBelow && rule.Value is > 0 and < 100)
            {
                marks.Add(rule.Value);
                if ((long)hp * 100 < (long)maxHp * rule.Value)
                {
                    passed.Add(rule.Value);
                }
            }
        }

        return (passed.Count + 1, marks.Count + 1);
    }

    // A boss at full health is not being fought. Of several, the one closest to falling.
    private (NpcDefinition Definition, int Hp, int MaxHp)? Fought()
    {
        (NpcDefinition Definition, int Hp, int MaxHp)? found = null;
        foreach (ReplicaEntity entity in Context.World.Entities)
        {
            if (entity.Npc is { } npc
                && entity.Vitals is { MaxHp: > 0 } vitals
                && vitals.Hp > 0
                && vitals.Hp < vitals.MaxHp
                && Context.Content.Definitions.Npcs.TryGet(npc, out NpcDefinition? definition)
                && definition.Boss
                && (found is not { } best || (long)vitals.Hp * best.MaxHp < (long)best.Hp * vitals.MaxHp))
            {
                found = (definition, vitals.Hp, vitals.MaxHp);
            }
        }

        return found;
    }
}
