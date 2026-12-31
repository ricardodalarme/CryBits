using System.Collections.Immutable;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Npcs;

/// <summary>When a behaviour rule applies.</summary>
public enum BehaviorWhen
{
    /// <summary>At any time.</summary>
    Always = 0,

    /// <summary>The NPC has someone to fight.</summary>
    Fighting = 1,

    /// <summary>The NPC has no one to fight.</summary>
    Calm = 2,

    /// <summary>Its health is below the value, in percent.</summary>
    HealthBelow = 3,

    /// <summary>Its foe is within the value, in tiles.</summary>
    TargetWithin = 4,

    /// <summary>Its foe is farther than the value, in tiles.</summary>
    TargetBeyond = 5,

    /// <summary>Another NPC nearby has health below the value, in percent.</summary>
    AllyHurt = 6,

    /// <summary>A roll below the value, in percent.</summary>
    Chance = 7,

    /// <summary>The game clock says it is day.</summary>
    ByDay = 8,

    /// <summary>The game clock says it is night.</summary>
    ByNight = 9,
}

/// <summary>What an NPC does when a rule applies.</summary>
public enum BehaviorDo
{
    /// <summary>Close in on the foe and attack it.</summary>
    Attack = 0,

    /// <summary>Attack from the amount of tiles away.</summary>
    KeepDistance = 1,

    /// <summary>Run from the foe.</summary>
    Flee = 2,

    /// <summary>Cast the spell of the rule.</summary>
    CastSpell = 3,

    /// <summary>Cast the spell of the rule on the hurt ally.</summary>
    HealAlly = 4,

    /// <summary>Send NPCs of the same kind within the amount of tiles after the foe, then keep reading rules.</summary>
    CallForHelp = 5,

    /// <summary>Walk around.</summary>
    Wander = 6,

    /// <summary>Stay where it is.</summary>
    StandStill = 7,

    /// <summary>Walk back to where it appeared.</summary>
    GoHome = 8,

    /// <summary>
    /// Call new helpers to its side until the amount of them is alive, then keep reading rules. Helpers
    /// leave when no one who calls their kind is fighting.
    /// </summary>
    Summon = 9,

    /// <summary>Say the text of the rule to those nearby, then keep reading rules.</summary>
    Say = 10,

    /// <summary>Restore health and mana and forget the waits of its rules, then keep reading rules.</summary>
    Recover = 11,
}

/// <summary>One behaviour rule: when this holds, do that, then wait. The first rule that fits wins.</summary>
public sealed record BehaviorRule
{
    /// <summary>The most rules one NPC may hold.</summary>
    public const int MaxRules = 12;

    /// <summary>When the rule applies.</summary>
    [Form("When")]
    public BehaviorWhen When { get; init; }

    /// <summary>The percent or tile count <see cref="When"/> compares with.</summary>
    [Form("Percent or tiles", Min = 0, Start = 0)]
    public int Value { get; init; }

    /// <summary>What the NPC does.</summary>
    [Form("Do")]
    public BehaviorDo Do { get; init; }

    /// <summary>The tile or helper count <see cref="Do"/> uses.</summary>
    [Form("Tiles or helpers", Min = 0, Start = 0)]
    public int Amount { get; init; }

    /// <summary>The spell of <see cref="BehaviorDo.CastSpell"/> and <see cref="BehaviorDo.HealAlly"/>.</summary>
    [Form("Spell")]
    public ContentId<SpellDefinition>? Spell { get; init; }

    /// <summary>The helper of <see cref="BehaviorDo.Summon"/>.</summary>
    [Form("Helper")]
    public ContentId<NpcDefinition>? Npc { get; init; }

    /// <summary>
    /// What <see cref="BehaviorDo.Say"/> says, or the warning said when <see cref="BehaviorDo.CastSpell"/>
    /// starts casting.
    /// </summary>
    [Form("Says")]
    public LocalizationKey Text { get; init; }

    /// <summary>The most helpers one rule keeps alive.</summary>
    public const int MaxSummons = 8;

    /// <summary>How long the rule is skipped after it was used.</summary>
    [Form("Wait", Min = 0, Start = 0, Unit = FormUnit.Seconds)]
    public int CooldownSeconds { get; init; }
}

/// <summary>A ready list of rules a maker can start from.</summary>
public enum BehaviorPreset
{
    /// <summary>Leaves the rules as they are.</summary>
    Keep = 0,

    /// <summary>Fights, and runs when badly hurt.</summary>
    Coward = 1,

    /// <summary>Fights to the end.</summary>
    Brawler = 2,

    /// <summary>Keeps its distance.</summary>
    Archer = 3,

    /// <summary>Heals its companions; choose the spell.</summary>
    Healer = 4,

    /// <summary>Fights and walks back to its post.</summary>
    Guard = 5,

    /// <summary>Calls its kind when it fights.</summary>
    PackHunter = 6,

    /// <summary>Walks around and never fights.</summary>
    Wanderer = 7,

    /// <summary>Stays at its post.</summary>
    ShopOwner = 8,
}

/// <summary>The rules behind the basic behaviours and the ready lists.</summary>
public static class BehaviorRules
{
    private static readonly BehaviorRule Fight = Rule(BehaviorWhen.Fighting, BehaviorDo.Attack);
    private static readonly BehaviorRule Stroll = Rule(BehaviorWhen.Calm, BehaviorDo.Wander);
    private static readonly BehaviorRule Home = Rule(BehaviorWhen.Calm, BehaviorDo.GoHome);
    private static readonly ImmutableArray<BehaviorRule> Aggressive = [Fight];
    private static readonly ImmutableArray<BehaviorRule> Fleeing = [Rule(BehaviorWhen.Fighting, BehaviorDo.Flee)];
    private static readonly ImmutableArray<BehaviorRule> Wandering = [Stroll];

    /// <summary>The rules an NPC follows: its own, or those of its basic behaviour when it has none.</summary>
    /// <param name="npc">The NPC.</param>
    public static ImmutableArray<BehaviorRule> Of(NpcDefinition npc)
    {
        ArgumentNullException.ThrowIfNull(npc);
        if (!npc.Rules.IsEmpty)
        {
            return npc.Rules;
        }

        return npc.Behavior switch
        {
            NpcBehavior.Aggressive => Aggressive,
            NpcBehavior.Flee => Fleeing,
            NpcBehavior.Wander => Wandering,
            _ => [],
        };
    }

    /// <summary>The rules of a ready list.</summary>
    /// <param name="preset">The list.</param>
    public static ImmutableArray<BehaviorRule> Preset(BehaviorPreset preset) =>
        preset switch
        {
            BehaviorPreset.Coward => [Rule(BehaviorWhen.HealthBelow, BehaviorDo.Flee, value: 50), Fight, Stroll],
            BehaviorPreset.Brawler => [Fight, Stroll],
            BehaviorPreset.Archer => [Rule(BehaviorWhen.Fighting, BehaviorDo.KeepDistance, amount: 4), Stroll],
            BehaviorPreset.Healer =>
            [
                Rule(BehaviorWhen.AllyHurt, BehaviorDo.HealAlly, value: 70, cooldown: 3),
                Rule(BehaviorWhen.Fighting, BehaviorDo.KeepDistance, amount: 4),
            ],
            BehaviorPreset.Guard => [Fight, Home],
            BehaviorPreset.PackHunter =>
            [
                Rule(BehaviorWhen.Fighting, BehaviorDo.CallForHelp, amount: 8, cooldown: 10),
                Fight,
                Stroll,
            ],
            BehaviorPreset.Wanderer => Wandering,
            BehaviorPreset.ShopOwner => [Home],
            _ => [],
        };

    private static BehaviorRule Rule(
        BehaviorWhen when,
        BehaviorDo does,
        int value = 0,
        int amount = 0,
        int cooldown = 0
    ) =>
        new()
        {
            When = when,
            Do = does,
            Value = value,
            Amount = amount,
            CooldownSeconds = cooldown,
        };
}
