using System.Globalization;
using System.Text;
using CryBits.Client.Screens;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Rules;
using CryBits.Core.Ids;

namespace CryBits.Client.Items;

/// <summary>How items, their slots and their effects are put into words.</summary>
public static class ItemText
{
    /// <summary>The localized name of an attribute.</summary>
    public static string AttributeName(ScreenContext context, AttributeKind kind) =>
        context.Texts.Local("ui.attribute." + kind, kind.ToString());

    /// <summary>The name of a built-in equipment slot.</summary>
    public static string SlotName(ScreenContext context, EquipmentSlot place) =>
        context.Texts.Local("ui.equipment.slot." + place, place.ToString());

    /// <summary>The name of an equipment slot by its position.</summary>
    public static string SlotName(ScreenContext context, int index)
    {
        if (index < EquipmentSlotCatalog.BuiltInCapacity)
        {
            return SlotName(context, (EquipmentSlot)index);
        }

        if (
            EquipmentSlotCatalog.TryGet(
                context.Content.Definitions,
                index - EquipmentSlotCatalog.BuiltInCapacity,
                out var definition,
                out var copy
            ) && definition is not null
        )
        {
            return definition.Copies > 1
                ? context.Texts.Format(
                    "ui.equipment.slot_copy",
                    "{0} {1}",
                    context.Texts.Text(definition.Name),
                    copy + 1
                )
                : context.Texts.Text(definition.Name);
        }

        return string.Empty;
    }

    private static string CustomSlotName(ScreenContext context, ContentId<EquipmentSlotDefinition> id)
    {
        foreach (var definition in context.Content.Definitions.EquipmentSlots.Items)
        {
            if (definition.Id == id)
            {
                return context.Texts.Text(definition.Name);
            }
        }

        return string.Empty;
    }

    /// <summary>The tooltip of an item: name, description, slot, modifiers, effects and a hint.</summary>
    public static string Describe(ScreenContext context, ItemDefinition item, string hint)
    {
        var text = new StringBuilder(context.Texts.Text(item.Name));
        if (item.Description is { } description)
        {
            text.Append('\n').Append(context.Texts.Text(description));
        }

        if (item.EquipSlot is { } place)
        {
            text.Append('\n').Append(SlotName(context, place));
        }
        else if (item.EquipSlotId is { } customSlot)
        {
            text.Append('\n').Append(CustomSlotName(context, customSlot));
        }

        foreach (var modifier in item.Modifiers)
        {
            text.Append('\n')
                .Append(
                    context.Texts.Format(
                        "ui.item.modifier",
                        "{0} {1}",
                        modifier.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
                        AttributeName(context, modifier.Kind)
                    )
                );
        }

        foreach (var modifier in item.StatModifiers)
        {
            var name = modifier.StatKey;
            foreach (var stat in context.Content.Definitions.Stats.Items)
            {
                if (string.Equals(stat.Key, modifier.StatKey, StringComparison.Ordinal))
                {
                    name = context.Texts.Text(stat.Name);
                    break;
                }
            }

            text.Append('\n')
                .Append(
                    context.Texts.Format(
                        "ui.item.modifier",
                        "{0} {1}",
                        modifier.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
                        name
                    )
                );
        }

        if (item.DamageType is { } damageType)
        {
            foreach (var definition in context.Content.Definitions.DamageTypes.Items)
            {
                if (definition.Id == damageType)
                {
                    text.Append('\n').Append(context.Texts.Text(definition.Name));
                    break;
                }
            }
        }

        if (item.Weapon is { } weapon)
        {
            var ticks = AttackTiming.For(weapon, context.Content.Rules.Combat).CycleTicks;
            text.Append('\n')
                .Append(context.Texts.Local("ui.item.weapon.shape." + weapon.Shape, weapon.Shape.ToString()));
            text.Append('\n').Append(context.Texts.Format("ui.item.weapon.reach", "Reach {0}", weapon.RangeTiles));
            if (ticks > 0)
            {
                text.Append('\n')
                    .Append(
                        context.Texts.Format(
                            "ui.item.weapon.speed",
                            "{0} attacks per second",
                            (30.0 / ticks).ToString("0.#", CultureInfo.CurrentCulture)
                        )
                    );
            }
        }

        foreach (var effect in item.Effects)
        {
            if (DescribeEffect(context, effect) is { } line)
            {
                text.Append('\n').Append(line);
            }
        }

        return text.Append('\n').Append(hint).ToString();
    }

    private static string StatusName(ScreenContext context, string key) =>
        context.Content.Definitions.Get<StatusDefinition>().Items.FirstOrDefault(s => s.Key == key) is { } status
            ? context.Texts.Text(status.Name)
            : key;

    private static string SpellName(ScreenContext context, string key) =>
        context.Content.Definitions.Get<SpellDefinition>().Items.FirstOrDefault(s => s.Key == key) is { } spell
            ? context.Texts.Text(spell.Name)
            : key;

    // Null for an effect the player sees or does not need told, such as a visual or a game variable.
    private static string? DescribeEffect(ScreenContext context, Effect effect) =>
        effect switch
        {
            DamageEffect damage => context.Texts.Format("ui.item.effect.damage", "-{0} hp", damage.Amount),
            HealEffect heal => context.Texts.Format("ui.item.effect.heal", "+{0} hp", heal.Amount),
            ChangeVitalEffect change => context.Texts.Format(
                "ui.item.effect.change_vital",
                "{0} {1}",
                change.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
                context.Texts.Local("ui.vital." + change.Vital, change.Vital.ToString())
            ),
            GiveItemEffect give => context.Texts.Format("ui.item.effect.give_item", "+{0} item", give.Amount),
            TakeItemEffect take => context.Texts.Format("ui.item.effect.take_item", "-{0} item", take.Amount),
            GiveExperienceEffect experience => context.Texts.Format(
                "ui.item.effect.experience",
                "+{0} experience",
                experience.Amount
            ),
            WarpEffect warp => context.Texts.Format(
                "ui.item.effect.warp",
                "warp to ({0}, {1})",
                warp.Position.X,
                warp.Position.Y
            ),
            SetRespawnEffect respawn => context.Texts.Format(
                "ui.item.effect.set_respawn",
                "respawn at ({0}, {1})",
                respawn.Position.X,
                respawn.Position.Y
            ),
            ApplyStatusEffect apply => context.Texts.Format(
                "ui.item.effect.apply_status_seconds",
                "{0} for {1} seconds",
                StatusName(context, apply.Status),
                (apply.DurationTicks / (double)context.Session.Link.TickRate).ToString(
                    "0.#",
                    CultureInfo.CurrentCulture
                )
            ),
            RemoveStatusEffect { Status.Length: > 0 } remove => context.Texts.Format(
                "ui.item.effect.remove_status",
                "remove {0}",
                StatusName(context, remove.Status)
            ),
            LearnSpellEffect learn => context.Texts.Format(
                "ui.item.effect.learn_spell",
                "teaches {0}",
                SpellName(context, learn.Spell)
            ),
            LearnRecipeEffect learnRecipe
                when context.Content.Definitions.Recipes.TryGet(learnRecipe.Recipe, out var recipe) =>
                context.Texts.Format(
                    "ui.item.effect.learn_recipe",
                    "teaches how to make {0}",
                    context.Texts.Text(recipe.Name)
                ),
            FullRestoreEffect => context.Texts.Local("ui.class.reward_restore", "full recovery"),
            GiveStatPointsEffect points => context.Texts.Format(
                "ui.class.stat_points",
                "+{0} stat points",
                points.Amount
            ),
            DrainEffect drain => context.Texts.Format("ui.item.effect.drain", "drains {0} hp", drain.Amount),
            ReviveEffect => context.Texts.Local("ui.item.effect.revive", "revives"),
            DashEffect dash => context.Texts.Format("ui.item.effect.dash", "dash {0} tiles", dash.Tiles),
            ResetStatsEffect => context.Texts.Local("ui.item.effect.reset_stats", "gives stat points back"),
            ChangeClassEffect change => context.Content.Definitions.Classes.TryGet(change.ClassId, out var next)
                ? context.Texts.Format("ui.item.effect.change_class", "makes you a {0}", context.Texts.Text(next.Name))
                : null,
            _ => null,
        };
}
