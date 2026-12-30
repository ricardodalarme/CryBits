using CryBits.Content.Definitions.Spells;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Kinds;

internal static class SpellKind
{
    public static DefinitionKind Create(string group) =>
        new(typeof(SpellDefinition), group)
        {
            Layout = new FormLayout(
                new SectionLayout("General", "Name", "Description", "Key"),
                new BlockLayout(
                    new SectionLayout("Look", "Icon", "School"),
                    new SectionLayout("Aim", "Target", "RangeTiles")
                ),
                new BlockLayout(
                    new SectionLayout("Area and targets", "RadiusTiles", "MaxTargets", "Area"),
                    new SectionLayout("Costs", "ManaCost", "HealthCost", "CostItem", "CostItemCount")
                ),
                new BlockLayout(
                    new SectionLayout(
                        "Timing",
                        "CastTicks",
                        "CooldownTicks",
                        "CooldownGroup",
                        "MoveWhileCasting",
                        "InterruptedByDamage"
                    ),
                    new SectionLayout("Learning", "LearnAtLevel", "Classes")
                ),
                new SectionLayout("On each target", "Effects"),
                new SectionLayout("On the caster", "CasterEffects"),
                new SectionLayout("Casting requires", "Conditions"),
                new BlockLayout(
                    new SectionLayout(
                        "Projectile",
                        "ProjectileSpeed",
                        "ProjectilePierce",
                        "ProjectileHoming",
                        "ProjectileSprite"
                    ),
                    new SectionLayout(
                        "Presentation",
                        "CastSound",
                        "CastingVisual",
                        "CastVisual",
                        "ProjectileVisual",
                        "ImpactVisual"
                    )
                )
            ),
            Panels = static (context, _) =>
                [
                    new PreviewPanelViewModel("In-game tooltip", (spell, content) =>
                        SpellPreview.Of(spell, content, context.AssetThumbnail)
                    ),
                ],
            Subtitle = static (spell, _) =>
                (SpellDefinition)spell is var cast && cast.LearnAtLevel > 0
                    ? FormattableString.Invariant($"{School(cast)}level {cast.LearnAtLevel}")
                    : $"{School((SpellDefinition)spell)}taught",
        };

    private static string School(SpellDefinition spell) =>
        spell.School.Length == 0 ? string.Empty : $"{spell.School} · ";
}
