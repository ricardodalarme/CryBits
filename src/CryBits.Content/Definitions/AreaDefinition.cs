using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>The shape of a ground area, in world space.</summary>
public enum AreaShape : byte
{
    /// <summary>A circle around the area's anchor.</summary>
    Circle = 0,

    /// <summary>A strip that starts at the anchor and runs along the facing.</summary>
    Line = 1,

    /// <summary>A fan that starts at the anchor and opens along the facing.</summary>
    Cone = 2,

    /// <summary>An axis-aligned rectangle centred on the area's anchor.</summary>
    Rectangle = 3,
}

/// <summary>Who a ground area affects.</summary>
public enum AreaTargets : byte
{
    /// <summary>Only characters opposed to the area's source.</summary>
    Enemies = 0,

    /// <summary>Only the source and its party or side.</summary>
    Allies = 1,

    /// <summary>Every living character in the area.</summary>
    Everyone = 2,
}

/// <summary>
/// A persistent ground area left by a spell or another effect. It warns, pulses, and can grow, move
/// or follow its caster.
/// </summary>
[FormType(
    TextKey = "area",
    NameHelp = "The name makers see in the area's definition.",
    DescriptionHelp = "A sentence about what the area does.",
    Groups = ["General", "Shape", "Timing", "Effects", "Movement", "Trap"]
)]
[Definition("area", List = "areas", Title = "Areas")]
public sealed record AreaDefinition : Definition<AreaDefinition>
{
    /// <summary>The farthest an area may extend, in tiles.</summary>
    public const int MaxTiles = 32;

    /// <summary>The longest warning or pulse interval, in ticks (ten minutes at 30 Hz).</summary>
    public const int MaxTicks = 30 * 600;

    /// <summary>The most pulses a finite area may have.</summary>
    public const int MaxPulses = 1000;

    /// <summary>What the area shape and its sizes mean together.</summary>
    [Form(
        "Shape",
        "Circle uses the radius, Line the length and width, Cone the length, and Rectangle the width and height.",
        Group = "Shape"
    )]
    public AreaShape Shape { get; init; } = AreaShape.Circle;

    /// <summary>Circle radius in tiles.</summary>
    [Form("Radius (tiles)", "Radius of a circle area, in tiles.", Group = "Shape", Min = 1, Max = MaxTiles, Start = 1)]
    public int RadiusTiles { get; init; } = 1;

    /// <summary>Line and cone length in tiles.</summary>
    [Form(
        "Length (tiles)",
        "How far a line or cone reaches ahead of its anchor, in tiles.",
        Group = "Shape",
        Min = 1,
        Max = MaxTiles,
        Start = 1
    )]
    public int LengthTiles { get; init; } = 1;

    /// <summary>Line and rectangle width in tiles.</summary>
    [Form(
        "Width (tiles)",
        "Width of a line or rectangle, in tiles.",
        Group = "Shape",
        Min = 1,
        Max = MaxTiles,
        Start = 1
    )]
    public int WidthTiles { get; init; } = 1;

    /// <summary>Rectangle height in tiles.</summary>
    [Form("Height (tiles)", "Height of a rectangle, in tiles.", Group = "Shape", Min = 1, Max = MaxTiles, Start = 1)]
    public int HeightTiles { get; init; } = 1;

    /// <summary>Ticks of warning before the first pulse.</summary>
    [Form(
        "Warning (ticks)",
        "Ticks before the first pulse; the ground shows a warning meanwhile. A trap uses this as its arming delay (30 ticks = 1 second).",
        Group = "Timing",
        Min = 0,
        Max = MaxTicks,
        Start = 30
    )]
    public int WarningTicks { get; init; } = 30;

    /// <summary>How many times the area pulses; zero lasts until its source dies or leaves the map.</summary>
    [Form(
        "Pulses",
        "How many times the effects pulse. Zero lasts until the caster dies or leaves the map. For a trap, how many times it triggers; zero re-arms forever.",
        Group = "Timing",
        Min = 0,
        Max = MaxPulses,
        Start = 1
    )]
    public int Pulses { get; init; } = 1;

    /// <summary>Ticks between pulses.</summary>
    [Form(
        "Pulse interval (ticks)",
        "Ticks between pulses (30 ticks = 1 second). Needed when there is more than one pulse. For a trap, the cooldown before it re-arms after triggering.",
        Group = "Timing",
        Min = 0,
        Max = MaxTicks,
        Start = 30
    )]
    public int PulseIntervalTicks { get; init; } = 30;

    /// <summary>Tiles added to every size after each pulse.</summary>
    [Form(
        "Grow per pulse (tiles)",
        "Tiles added to the size after each pulse. Zero keeps the size.",
        Group = "Movement",
        Min = 0,
        Max = MaxTiles,
        Start = 0
    )]
    public int GrowPerPulseTiles { get; init; }

    /// <summary>Tiles the area moves along its facing after each pulse.</summary>
    [Form(
        "Move per pulse (tiles)",
        "Tiles the area moves along its facing after each pulse. Zero stays put.",
        Group = "Movement",
        Min = 0,
        Max = MaxTiles,
        Start = 0
    )]
    public int MovePerPulseTiles { get; init; }

    /// <summary>Whether the area stays on its caster, like an aura.</summary>
    [Form("Follows the caster", "When on, the area stays on its caster like an aura.", Group = "Movement")]
    public bool FollowCaster { get; init; }

    /// <summary>Who the area affects.</summary>
    [Form(
        "Affects",
        "Enemies hurts opponents, Allies helps the caster's side, and Everyone affects every living character inside.",
        Group = "Effects"
    )]
    public AreaTargets Targets { get; init; } = AreaTargets.Enemies;

    /// <summary>Effects applied once to a character when it enters the active area.</summary>
    [Form("When entered", "Effects applied to a character as it enters the active area.", Group = "Effects")]
    public ImmutableArray<Effect> EnterEffects
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>Effects applied to every character inside on each pulse.</summary>
    [Form("On each pulse", "Effects applied to every character inside the area on each pulse.", Group = "Effects")]
    public ImmutableArray<Effect> StayEffects
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>Effects applied once to a character when it leaves an active area.</summary>
    [Form("When left", "Effects applied to a character as it leaves an active area.", Group = "Effects")]
    public ImmutableArray<Effect> LeaveEffects
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>
    /// Whether this area is a trap: hidden from enemies until they detect it, visible to its owner and
    /// party, and set off once when an enemy enters.
    /// </summary>
    /// <remarks>
    /// A trap reuses the area shape, warning time as its arming delay, enter effects as what triggers,
    /// pulses as the number of triggers (<c>0</c> re-arms forever) and pulse interval as its cooldown.
    /// Its targets are always enemies and it never grows, moves or follows its owner.
    /// </remarks>
    [Form(
        "Is a trap",
        "When on, the area is a trap hidden from enemies until they detect it, visible to the owner and party, and set off by an entering enemy. Use the warning as its arming delay, enter effects as the trigger, pulses as the trigger count (0 re-arms forever) and pulse interval as its cooldown.",
        Group = "Trap"
    )]
    public bool IsTrap { get; init; }

    /// <summary>The most live traps of this definition one owner may have at once.</summary>
    [Form(
        "Most per owner",
        "The most live traps of this definition one owner may have at once.",
        Group = "Trap",
        Min = 1,
        Max = 32
    )]
    public int MaxPerOwner { get; init; } = 3;

    /// <summary>The status key that lets an enemy see the trap regardless of perception; blank for none.</summary>
    [Form(
        "Detection status key",
        "Optional active status key that reveals this trap to an enemy, such as detect_traps.",
        Group = "Trap",
        Trim = true
    )]
    public string DetectionStatusKey { get; init; } = string.Empty;

    /// <summary>The stat key an enemy checks to notice the trap; blank for no perception check.</summary>
    [Form(
        "Perception stat key",
        "Stat key an enemy checks to notice the trap, such as will. Blank disables the perception check.",
        Group = "Trap",
        Trim = true
    )]
    public string PerceptionStatKey { get; init; } = "will";

    /// <summary>The perception value needed to notice the trap; zero disables the perception check.</summary>
    [Form(
        "Perception difficulty",
        "Minimum perception stat value needed to notice the trap. Zero disables the perception check.",
        Group = "Trap",
        Min = 0,
        Max = 9999
    )]
    public int PerceptionDifficulty { get; init; } = 10;

    /// <summary>How near an enemy must stand to notice the trap, in tiles.</summary>
    [Form(
        "Detection radius (tiles)",
        "How near an enemy must stand to see the trap when its detection status or perception check succeeds.",
        Group = "Trap",
        Min = 1,
        Max = MaxTiles
    )]
    public int DetectionRadiusTiles { get; init; } = 8;
}
