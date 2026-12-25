using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using System.Globalization;
using System.Text;

namespace CryBits.Client.Screens.Shared;

/// <summary>How items, their slots and their effects are put into words.</summary>
public static class ItemText
{
    /// <summary>The localized name of an attribute.</summary>
    public static string AttributeName(ScreenContext context, AttributeKind kind) => context.Texts.Local("ui.attribute." + kind, kind.ToString());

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

        if (EquipmentSlotCatalog.TryGet(context.Content.Definitions, index - EquipmentSlotCatalog.BuiltInCapacity, out var definition, out var copy)
            && definition is not null)
        {
            return definition.Copies > 1
                ? context.Texts.Format("ui.equipment.slot_copy", "{0} {1}", context.Texts.Text(definition.Name), copy + 1)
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
            text.Append('\n').Append(context.Texts.Format(
                "ui.item.modifier",
                "{0} {1}",
                modifier.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
                AttributeName(context, modifier.Kind)));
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

            text.Append('\n').Append(context.Texts.Format(
                "ui.item.modifier",
                "{0} {1}",
                modifier.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
                name));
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
            var ticks = weapon.AttackTicks > 0 ? weapon.AttackTicks : context.Content.Rules.Combat.AttackCooldownTicks;
            text.Append('\n').Append(context.Texts.Local("ui.item.weapon.shape." + weapon.Shape, weapon.Shape.ToString()));
            text.Append('\n').Append(context.Texts.Format("ui.item.weapon.reach", "Reach {0}", weapon.RangeTiles));
            if (ticks > 0)
            {
                text.Append('\n').Append(context.Texts.Format(
                    "ui.item.weapon.speed",
                    "{0} attacks per second",
                    (30.0 / ticks).ToString("0.#", CultureInfo.CurrentCulture)));
            }
        }

        foreach (var effect in item.Effects)
        {
            text.Append('\n').Append(DescribeEffect(context, effect));
        }

        return text.Append('\n').Append(hint).ToString();
    }

    private static string DescribeEffect(ScreenContext context, Effect effect) => effect switch
    {
        DamageEffect damage => context.Texts.Format("ui.item.effect.damage", "-{0} hp", damage.Amount),
        HealEffect heal => context.Texts.Format("ui.item.effect.heal", "+{0} hp", heal.Amount),
        ChangeVitalEffect change => context.Texts.Format(
            "ui.item.effect.change_vital",
            "{0} {1}",
            change.Amount.ToString("+0;-0", CultureInfo.InvariantCulture),
            context.Texts.Local("ui.vital." + change.Vital, change.Vital.ToString())),
        GiveItemEffect give => context.Texts.Format("ui.item.effect.give_item", "+{0} item", give.Amount),
        TakeItemEffect take => context.Texts.Format("ui.item.effect.take_item", "-{0} item", take.Amount),
        GiveExperienceEffect experience => context.Texts.Format(
            "ui.item.effect.experience",
            "+{0} experience",
            experience.Amount),
        WarpEffect warp => context.Texts.Format(
            "ui.item.effect.warp",
            "warp to ({0}, {1})",
            warp.Position.X,
            warp.Position.Y),
        SetRespawnEffect respawn => context.Texts.Format(
            "ui.item.effect.set_respawn",
            "respawn at ({0}, {1})",
            respawn.Position.X,
            respawn.Position.Y),
        ApplyStatusEffect apply => context.Texts.Format(
            "ui.item.effect.apply_status",
            "{0} for {1} ticks",
            apply.Status,
            apply.DurationTicks),
        RemoveStatusEffect remove => context.Texts.Format(
            "ui.item.effect.remove_status",
            "remove {0}",
            remove.Status),
        _ => effect.Type,
    };
}
