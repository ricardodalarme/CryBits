using System.Collections.Immutable;
using System.Text.RegularExpressions;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>Whether a status effect helps, harms, or is neutral to the affected character.</summary>
public enum StatusPolarity : byte
{
    /// <summary>A beneficial status (buff) that a player can right-click to cancel.</summary>
    Positive = 0,

    /// <summary>A harmful status (debuff) subject to Fair Play checks and resistance.</summary>
    Negative = 1,

    /// <summary>A neutral status effect.</summary>
    Neutral = 2,
}

/// <summary>Broad category used for dispelling/curing statuses and diminishing returns.</summary>
public enum StatusCategory : byte
{
    /// <summary>Uncategorized status.</summary>
    None = 0,

    /// <summary>Poison or venom effects removed by antidotes.</summary>
    Poison = 1,

    /// <summary>Curse effects.</summary>
    Curse = 2,

    /// <summary>Magical effects.</summary>
    Magic = 3,

    /// <summary>Bleeding effects.</summary>
    Bleed = 4,

    /// <summary>Burning / fire over-time effects.</summary>
    Burn = 5,

    /// <summary>Crowd-control effects (stun, root, sleep, fear, silence).</summary>
    Control = 6,

    /// <summary>Beneficial blessings and wards.</summary>
    Blessing = 7,
}

/// <summary>Ready-made archetype presets for common RPG status effects.</summary>
public enum StatusPreset : byte
{
    /// <summary>Fully custom status configured by its individual fields.</summary>
    Custom = 0,

    /// <summary>Cannot move, turn, attack, cast, use items, or talk.</summary>
    Stun = 1,

    /// <summary>Cannot move, but can still act.</summary>
    Root = 2,

    /// <summary>Cannot cast spells or talk.</summary>
    Silence = 3,

    /// <summary>Reduced movement speed.</summary>
    Slow = 4,

    /// <summary>Incapacitated until damaged or expired.</summary>
    Sleep = 5,

    /// <summary>Impaired accuracy/vision.</summary>
    Blind = 6,

    /// <summary>Forced away / unable to attack or cast.</summary>
    Fear = 7,

    /// <summary>Forces target focus on the caster.</summary>
    Taunt = 8,

    /// <summary>Hidden from others; breaks on attack or damage.</summary>
    Invisible = 9,

    /// <summary>Cannot take damage.</summary>
    Invulnerable = 10,

    /// <summary>Cannot perform weapon attacks.</summary>
    Disarm = 11,

    /// <summary>Alters visual appearance/tint.</summary>
    Transform = 12,

    /// <summary>Periodic burn damage.</summary>
    Burn = 13,

    /// <summary>Periodic poison damage (stackable).</summary>
    Poison = 14,

    /// <summary>Periodic bleed damage.</summary>
    Bleed = 15,

    /// <summary>Increased movement speed.</summary>
    Haste = 16,
}

/// <summary>How re-applying a status that is already active on a target behaves.</summary>
public enum StatusStackRule : byte
{
    /// <summary>Resets the remaining time to the new duration without adding stacks.</summary>
    Refresh = 0,

    /// <summary>Adds the new duration onto the remaining time, up to <see cref="StatusDefinition.MaxDurationTicks"/>.</summary>
    Extend = 1,

    /// <summary>Increments stacks up to <see cref="StatusDefinition.MaxStacks"/> and refreshes duration.</summary>
    Stack = 2,

    /// <summary>Keeps whichever instance has the longer remaining duration or larger shield.</summary>
    Strongest = 3,

    /// <summary>Each caster maintains an independent instance on the target.</summary>
    PerCaster = 4,

    /// <summary>Refuses re-application while the status is already active.</summary>
    Refuse = 5,
}

/// <summary>Events that automatically end an active status early.</summary>
[Flags]
public enum StatusEndTrigger : ushort
{
    /// <summary>Ends only when its timer expires or it is explicitly removed.</summary>
    None = 0,

    /// <summary>Ends when the affected character takes damage.</summary>
    Damage = 1 << 0,

    /// <summary>Ends when the affected character moves.</summary>
    Move = 1 << 1,

    /// <summary>Ends when the affected character attacks.</summary>
    Attack = 1 << 2,

    /// <summary>Ends when the affected character changes maps.</summary>
    MapChange = 1 << 3,

    /// <summary>Ends when the affected character logs out.</summary>
    Logout = 1 << 4,

    /// <summary>Ends when the affected character dies.</summary>
    Death = 1 << 5,
}

/// <summary>Action restrictions imposed while a status is active.</summary>
[Flags]
public enum StatusRestriction : ushort
{
    /// <summary>No action restrictions.</summary>
    None = 0,

    /// <summary>Cannot move.</summary>
    CannotMove = 1 << 0,

    /// <summary>Cannot turn to face another direction.</summary>
    CannotTurn = 1 << 1,

    /// <summary>Cannot attack.</summary>
    CannotAttack = 1 << 2,

    /// <summary>Cannot cast spells.</summary>
    CannotCast = 1 << 3,

    /// <summary>Cannot use items.</summary>
    CannotUseItems = 1 << 4,

    /// <summary>Cannot talk to NPCs or open dialogues.</summary>
    CannotTalk = 1 << 5,

    /// <summary>Hidden from other observers.</summary>
    Invisible = 1 << 6,

    /// <summary>Cannot be targeted by others.</summary>
    Untargetable = 1 << 7,

    /// <summary>Cannot take damage.</summary>
    Invulnerable = 1 << 8,
}

/// <summary>
/// Immutable authoring definition of a status effect (buff, debuff, poison, stun, shield, etc.).
/// </summary>
public sealed partial record StatusDefinition : Definition<StatusDefinition>
{
    /// <summary>Maximum length of a status key in characters.</summary>
    public const int MaxKeyLength = 64;

    /// <summary>Maximum stack count allowed on any status definition.</summary>
    public const int MaxAllowedStacks = 99;

    private readonly string _key = string.Empty;

    /// <summary>
    /// Stable lowercase key referenced by <see cref="ApplyStatusEffect"/>,
    /// <see cref="RemoveStatusEffect"/>, <see cref="HasStatusCondition"/>, and character saves.
    /// </summary>
    public required string Key
    {
        get => _key;
        init
        {
            if (!IsValidKey(value))
            {
                throw new ArgumentException(
                    $"Status key '{value}' must be 1..{MaxKeyLength} lowercase letters, digits, underscores, or dots.",
                    nameof(Key));
            }

            _key = value;
        }
    }

    /// <summary>Optional icon asset shown on the HUD, target frame, and party list.</summary>
    public AssetId Icon { get; init; } = AssetId.Empty;

    /// <summary>Whether the status is positive (buff), negative (debuff), or neutral.</summary>
    public StatusPolarity Polarity { get; init; } = StatusPolarity.Negative;

    /// <summary>Category used for curing/dispelling by kind and diminishing returns.</summary>
    public StatusCategory Category { get; init; } = StatusCategory.None;

    /// <summary>Optional ready-made preset describing the archetype.</summary>
    public StatusPreset Preset { get; init; } = StatusPreset.Custom;

    /// <summary>Optional visual tint applied to the status badge and character.</summary>
    public LookTint? Tint { get; init; }

    /// <summary>The effect that keeps playing on a character while the status lasts.</summary>
    public ContentId<VisualEffectDefinition>? Visual { get; init; }

    /// <summary>Default duration in simulation ticks; zero means until explicitly removed.</summary>
    public int DurationTicks { get; init; } = 100;

    /// <summary>When <see langword="true"/>, remaining duration continues counting down while logged out.</summary>
    public bool CountsOffline { get; init; }

    /// <summary>Events that end this status early.</summary>
    public StatusEndTrigger EndTriggers { get; init; } = StatusEndTrigger.Death;

    /// <summary>How re-applying this status behaves when it is already active.</summary>
    public StatusStackRule Stacking { get; init; } = StatusStackRule.Refresh;

    /// <summary>Maximum stack count when <see cref="Stacking"/> is <see cref="StatusStackRule.Stack"/>.</summary>
    public int MaxStacks { get; init; } = 1;

    /// <summary>Maximum duration in ticks when <see cref="Stacking"/> is <see cref="StatusStackRule.Extend"/>; 0 = unlimited.</summary>
    public int MaxDurationTicks { get; init; }

    /// <summary>Action restrictions imposed while this status is active.</summary>
    public StatusRestriction Restrictions { get; init; } = StatusRestriction.None;

    /// <summary>Percentage modifier to movement speed (e.g. -40 for Slow, +35 for Haste).</summary>
    public int MoveSpeedPercent { get; init; }

    /// <summary>Absorptive shield HP granted while active (scaled by stacks).</summary>
    public int ShieldAmount { get; init; }

    /// <summary>Interval in ticks between periodic damage/heal pulses; 0 disables pulses.</summary>
    public int PeriodicIntervalTicks { get; init; }

    /// <summary>HP damage dealt per pulse per stack.</summary>
    public int PeriodicDamage { get; init; }

    /// <summary>
    /// Damage type of <see cref="PeriodicDamage"/>, which decides the target's resistance, or
    /// <see langword="null"/> for untyped damage.
    /// </summary>
    public ContentId<DamageTypeDefinition>? PeriodicDamageType { get; init; }

    /// <summary>HP healed per pulse per stack.</summary>
    public int PeriodicHeal { get; init; }

    /// <summary>Light radius in tiles emitted around the affected character (0..16).</summary>
    public int LightRadiusTiles { get; init; }

    /// <summary>Optional stat key used to compute resistance chance (e.g. <c>will</c> or <c>endurance</c>).</summary>
    public string ResistStatKey { get; init; } = string.Empty;

    /// <summary>Resistance chance in per mille per point of <see cref="ResistStatKey"/> (capped at 750).</summary>
    public int ResistPerPointPerMille { get; init; }

    /// <summary>
    /// When <see langword="true"/>, repeated applications in the same category shorten duration
    /// (100% -> 50% -> 25% -> immune) until the diminishing-returns window expires.
    /// </summary>
    public bool DiminishingReturns { get; init; }

    /// <summary>Built-in attribute modifiers granted per stack while active.</summary>
    public ImmutableArray<AttributeModifier> Modifiers { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>Content-defined stat modifiers granted per stack while active.</summary>
    public ImmutableArray<StatModifier> StatModifiers { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>Effects triggered when the status is first applied.</summary>
    public ImmutableArray<Effect> OnStartEffects { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>Effects triggered when the status expires or is removed.</summary>
    public ImmutableArray<Effect> OnEndEffects { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>Effects triggered when stacks reach <see cref="MaxStacks"/>.</summary>
    public ImmutableArray<Effect> OnMaxStackEffects { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>Effects triggered on the victim when the affected character lands a hit.</summary>
    public ImmutableArray<Effect> OnHitEffects { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>Effects triggered on the attacker when the affected character is hit.</summary>
    public ImmutableArray<Effect> WhenHitEffects { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>Validates that <paramref name="key"/> is a legal status key.</summary>
    public static bool IsValidKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && key.Length <= MaxKeyLength && KeyPattern().IsMatch(key);

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex KeyPattern();
}
