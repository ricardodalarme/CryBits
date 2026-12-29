using System.Globalization;
using System.Text;
using CryBits.Client.Combat;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Spells;

/// <summary>Casting a known spell and saying what it is, for the spell book and the hotbar.</summary>
public sealed class SpellCasting(ScreenContext context)
{
    private PlayerTarget Target => Context.State<PlayerTarget>();
    private ScreenContext Context => context;

    private IReadOnlyList<SpellSlot> Known => Context.Self?.Get<Spellbook>().Known ?? [];

    /// <summary>The one of this window list.</summary>
    public static SpellCasting Of(ScreenContext context) => context.Shared(static c => new SpellCasting(c));

    /// <summary>Casts a known spell at the selected character.</summary>
    public void Cast(ContentId<SpellDefinition> spell)
    {
        var target = Target.Key;
        Context.Requests.Send(() => new SpellSender(Context.Session.Commands).CastSpellAsync(spell, target));
    }

    /// <summary>The hotbar cell of a bound spell.</summary>
    /// <param name="id">The spell.</param>
    /// <param name="index">The hotbar position.</param>
    /// <param name="key">The key that uses the position.</param>
    /// <param name="clear">Takes the spell off the hotbar.</param>
    public ListEntry HotbarEntry(ContentId<SpellDefinition> id, int index, string key, Action clear)
    {
        if (Spell(id) is not { } spell)
        {
            return new ListEntry(
                string.Empty,
                clear,
                new ItemSlot(null, key, Context.Texts.Local("ui.spells.unknown", "Unknown spell"), IsEmpty: true)
            );
        }

        var seconds = CooldownSeconds(id);
        return new ListEntry(
            Context.Texts.Text(spell.Name),
            clear,
            new ItemSlot(
                spell.Icon.IsEmpty ? null : spell.Icon,
                seconds > 0 ? string.Create(CultureInfo.InvariantCulture, $"{seconds}s") : key,
                Context.Texts.Format(
                    "ui.hotbar.tooltip",
                    "{0}\nHotbar {1}\nPress {2} to use\nClick to clear",
                    Context.Texts.Text(spell.Name),
                    index + 1,
                    key
                )
                    + "\n"
                    + Describe(id, spell)
            )
        );
    }

    /// <summary>
    /// The known spells the spell book lists, in its order, each with its place among the known spells.
    /// A spell the content no longer has is left out.
    /// </summary>
    public IReadOnlyList<(int Known, ContentId<SpellDefinition> Id, SpellDefinition Spell)> Listed()
    {
        var known = Known;
        var listed = new List<(int, ContentId<SpellDefinition>, SpellDefinition)>(known.Count);
        for (var index = 0; index < known.Count; index++)
        {
            if (Spell(known[index].Spell) is { } spell)
            {
                listed.Add((index, known[index].Spell, spell));
            }
        }

        return listed;
    }

    /// <summary>A spell of the game, or <see langword="null"/>.</summary>
    public SpellDefinition? Spell(ContentId<SpellDefinition> id) =>
        Context.Content.Definitions.Spells.TryGet(id, out var spell) ? spell : null;

    /// <summary>The server ticks of one second.</summary>
    public int TickRate => Math.Max(1, Context.Session.Link.TickRate);

    /// <summary>The whole seconds until a known spell is ready.</summary>
    public int CooldownSeconds(ContentId<SpellDefinition> id)
    {
        foreach (var known in Known)
        {
            if (known.Spell == id)
            {
                var left = known.ReadyAtTick.Value - (long)Context.World.LastServerTick;
                return left <= 0 ? 0 : (int)((left + TickRate - 1) / TickRate);
            }
        }

        return 0;
    }

    /// <summary>What a spell does and costs, in words.</summary>
    public string Describe(ContentId<SpellDefinition> id, SpellDefinition spell)
    {
        var text = new StringBuilder();
        if (spell.Description is { } key)
        {
            text.AppendLine(Context.Texts.Text(key));
        }

        var parts = new List<string>();
        if (spell.ManaCost > 0)
        {
            parts.Add(Context.Texts.Format("ui.spells.mana", "{0} mana", spell.ManaCost));
        }

        if (spell.HealthCost > 0)
        {
            parts.Add(Context.Texts.Format("ui.spells.health", "{0} health", spell.HealthCost));
        }

        if (spell.CostItem is { } item && Context.Content.Definitions.Items.TryGet(item, out var definition))
        {
            parts.Add(
                Context.Texts.Format(
                    "ui.spells.item",
                    "{0} x{1}",
                    Context.Texts.Text(definition.Name),
                    Math.Max(1, spell.CostItemCount)
                )
            );
        }

        parts.Add(
            spell.CastTicks == 0
                ? Context.Texts.Local("ui.spells.instant", "Instant")
                : Context.Texts.Format("ui.spells.cast_time", "{0:0.#}s to cast", spell.CastTicks / (double)TickRate)
        );
        if (spell.CooldownTicks > 0)
        {
            parts.Add(
                Context.Texts.Format("ui.spells.cooldown", "{0:0.#}s cooldown", spell.CooldownTicks / (double)TickRate)
            );
        }

        if (spell.Target is SpellTarget.Enemy or SpellTarget.Ally && spell.RangeTiles > 0)
        {
            parts.Add(Context.Texts.Format("ui.spells.range", "Range {0}", spell.RangeTiles));
        }

        text.Append(string.Join(", ", parts));
        var seconds = CooldownSeconds(id);
        if (seconds > 0)
        {
            text.AppendLine();
            text.Append(Context.Texts.Format("ui.spells.ready_in", "Ready in {0}s", seconds));
        }

        return text.ToString();
    }
}
