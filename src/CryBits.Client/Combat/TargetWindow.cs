using CryBits.Client.Screens;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Content.Definitions;
using CryBits.Rendering.Views;

namespace CryBits.Client.Combat;

/// <summary>The current target the HUD shows: the NPC or player targeted or fought, with its live health.</summary>
public sealed class TargetWindow(ScreenContext context) : ClientWindow(context)
{
    private readonly PlayerTarget _target = PlayerTarget.Of(context);

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        ScreenTexts texts = Context.Texts;
        bindings.Values["hud.target_title"] = () => texts.Local("ui.hud.target_title", "Target");
        bindings.Values["target.name"] = () => _target.Entity is { } target ? Name(target) : string.Empty;
        bindings.Values["target.level"] = () => _target.Entity is { } target
            ? texts.Format("ui.hud.target_level", "Level {0}", Level(target))
            : string.Empty;
        bindings.Values["target.health"] = () => _target.Entity is { } target
            ? texts.Format("ui.hud.target_health", "Health {0}/{1}", target.Vitals.Hp, target.Vitals.MaxHp)
            : string.Empty;
        bindings.Percents["target.health_percent"] = () => _target.Entity is { Vitals: { MaxHp: > 0 } vitals }
            ? Math.Clamp(100.0 * vitals.Hp / vitals.MaxHp, 0, 100)
            : 0;
        bindings.Flags["target.visible"] = () => _target.Entity is not null;
    }

    private string Name(ReplicaEntity target)
    {
        if (target.Npc is { } npc && Context.Content.Definitions.Npcs.TryGet(npc, out NpcDefinition? definition))
        {
            return Context.Texts.Text(definition.Name);
        }

        if (target.Profile is { } profile && profile.Name.Length > 0)
        {
            return profile.Name;
        }

        return Context.Names.Of(target.Key);
    }

    private static int Level(ReplicaEntity target) =>
        target.Progression is { Level: > 0 } progression ? progression.Level : 1;
}
