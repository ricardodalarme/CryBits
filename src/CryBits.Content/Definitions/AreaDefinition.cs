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
    Groups = ["General", "Shape", "Timing", "Effects", "Movement"]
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
    [Form(
        "Radius",
        "Radius of a circle area, in tiles.",
        Group = "Shape",
        Min = 1,
        Max = MaxTiles,
        Start = 1,
        Unit = FormUnit.Tiles
    )]
    public int RadiusTiles { get; init; } = 1;

    /// <summary>Line and cone length in tiles.</summary>
    [Form(
        "Length",
        "How far a line or cone reaches ahead of its anchor, in tiles.",
        Group = "Shape",
        Min = 1,
        Max = MaxTiles,
        Start = 1,
        Unit = FormUnit.Tiles
    )]
    public int LengthTiles { get; init; } = 1;

    /// <summary>Line and rectangle width in tiles.</summary>
    [Form(
        "Width",
        "Width of a line or rectangle, in tiles.",
        Group = "Shape",
        Min = 1,
        Max = MaxTiles,
        Start = 1,
        Unit = FormUnit.Tiles
    )]
    public int WidthTiles { get; init; } = 1;

    /// <summary>Rectangle height in tiles.</summary>
    [Form(
        "Height",
        "Height of a rectangle, in tiles.",
        Group = "Shape",
        Min = 1,
        Max = MaxTiles,
        Start = 1,
        Unit = FormUnit.Tiles
    )]
    public int HeightTiles { get; init; } = 1;

    /// <summary>Ticks of warning before the first pulse.</summary>
    [Form(
        "Warning",
        "Time before the first pulse; the ground shows a warning meanwhile.",
        Group = "Timing",
        Min = 0,
        Max = MaxTicks,
        Start = 30,
        Unit = FormUnit.Ticks
    )]
    public int WarningTicks { get; init; } = 30;

    /// <summary>How many times the area pulses; zero lasts until its source dies or leaves the map.</summary>
    [Form(
        "Pulses",
        "How many times the effects pulse. Zero lasts until the caster dies or leaves the map.",
        Group = "Timing",
        Min = 0,
        Max = MaxPulses,
        Start = 1
    )]
    public int Pulses { get; init; } = 1;

    /// <summary>Ticks between pulses.</summary>
    [Form(
        "Pulse interval",
        "Time between pulses. Needed when there is more than one pulse.",
        Group = "Timing",
        Min = 0,
        Max = MaxTicks,
        Start = 30,
        Unit = FormUnit.Ticks
    )]
    public int PulseIntervalTicks { get; init; } = 30;

    /// <summary>Tiles added to every size after each pulse.</summary>
    [Form(
        "Grow per pulse",
        "Tiles added to the size after each pulse. Zero keeps the size.",
        Group = "Movement",
        Min = 0,
        Max = MaxTiles,
        Start = 0,
        Unit = FormUnit.Tiles
    )]
    public int GrowPerPulseTiles { get; init; }

    /// <summary>Tiles the area moves along its facing after each pulse.</summary>
    [Form(
        "Move per pulse",
        "Tiles the area moves along its facing after each pulse. Zero stays put.",
        Group = "Movement",
        Min = 0,
        Max = MaxTiles,
        Start = 0,
        Unit = FormUnit.Tiles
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
}
