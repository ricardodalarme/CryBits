using System.Collections.Immutable;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Definitions;

/// <summary>Who watches a cutscene that an event starts.</summary>
public enum CutsceneAudience : byte
{
    /// <summary>Only the player the event runs for.</summary>
    Player = 0,

    /// <summary>That player and the members of their party on the same map.</summary>
    Party = 1,
}

/// <summary>What the camera of a <see cref="CameraStep"/> looks at.</summary>
public enum CameraFocus : byte
{
    /// <summary>The watching player: how the camera returns.</summary>
    Player = 0,

    /// <summary>The nearest character of one NPC kind, followed while it moves.</summary>
    Npc = 1,

    /// <summary>A tile of the map.</summary>
    Tile = 2,

    /// <summary>One of the scene's actors, followed while it moves.</summary>
    Actor = 3,
}

/// <summary>Something an actor does once.</summary>
public enum ActorAnimation : byte
{
    /// <summary>A swing.</summary>
    Attack = 0,

    /// <summary>Casting.</summary>
    Cast = 1,

    /// <summary>Flinching from a blow.</summary>
    Hurt = 2,

    /// <summary>Falling down, where it stays.</summary>
    Death = 3,
}

/// <summary>
/// A short scene on a time line: the camera moves, the screen fades and titles appear while the watchers
/// stand still and cannot be hurt. The server only knows how long it takes; each player's program plays it.
/// </summary>
[Definition("cutscene", List = "cutscenes", Title = "Cutscenes")]
public sealed record CutsceneDefinition : Definition<CutsceneDefinition>
{
    /// <summary>The longest a scene can be, in ticks: five minutes.</summary>
    public const int MaxTicks = 30 * 300;

    /// <summary>The most steps of one scene.</summary>
    public const int MaxSteps = 256;

    private readonly ImmutableArray<CutsceneStep> _steps = [];

    /// <summary>What happens and when.</summary>
    [Form(Hidden = true)] // The editor adds its own rows, one kind of step each.
    public ImmutableArray<CutsceneStep> Steps
    {
        get => _steps;
        init => _steps = ContentArrays.Normalize(value);
    }

    /// <summary>Who watches.</summary>
    public CutsceneAudience Audience { get; init; }

    /// <summary>Whether a watcher cannot skip it.</summary>
    public bool Unskippable { get; init; }

    /// <summary>
    /// Whether skipping takes more than half of those watching to ask for it, and then ends it for all.
    /// </summary>
    public bool SkipByVote { get; init; }

    /// <summary>
    /// Whether the watchers can be attacked, and the scene ends for one who is hit; otherwise nothing can
    /// hurt them.
    /// </summary>
    public bool EndsWhenHit { get; init; }

    /// <summary>
    /// Where the watchers stand when it is over, watched or skipped, on the map it was played on; none
    /// leaves them where they were.
    /// </summary>
    public TilePosition? EndsAt { get; init; }

    /// <summary>How long the scene takes, in ticks: until the last step is done.</summary>
    public int Length() =>
        // Added as longs: a file can hold numbers that are refused but must not wrap around before that.
        Steps.IsDefaultOrEmpty
            ? 0
            : (int)Math.Clamp(Steps.Max(static step => (long)step.At + step.Duration), 0, MaxTicks);
}

/// <summary>One thing on the time line of a cutscene.</summary>
public abstract record CutsceneStep
{
    /// <summary>When it starts, in ticks from the beginning of the scene.</summary>
    public int At { get; init; }

    /// <summary>How long it takes, in ticks.</summary>
    public int Duration { get; init; }
}

/// <summary>Moves the camera to something over the duration, then keeps looking at it.</summary>
public sealed record CameraStep : CutsceneStep
{
    /// <summary>What to look at.</summary>
    public CameraFocus Focus { get; init; }

    /// <summary>The kind of NPC, for <see cref="CameraFocus.Npc"/>.</summary>
    public ContentId<NpcDefinition> Npc { get; init; }

    /// <summary>The tile, for <see cref="CameraFocus.Tile"/>.</summary>
    public TilePosition Tile { get; init; }

    /// <summary>The name of the actor, for <see cref="CameraFocus.Actor"/>.</summary>
    public string Actor { get; init; } = string.Empty;
}

/// <summary>Turns the screen black over the duration, or back from black.</summary>
public sealed record FadeStep : CutsceneStep
{
    /// <summary>Whether it goes to black; otherwise it comes back.</summary>
    public bool Out { get; init; }
}

/// <summary>Slides the black bars of a film in, or out again.</summary>
public sealed record BarsStep : CutsceneStep
{
    /// <summary>Whether the bars leave.</summary>
    public bool Hide { get; init; }
}

/// <summary>Shows large words over the scene for the duration.</summary>
public sealed record TitleStep : CutsceneStep
{
    /// <summary>The words.</summary>
    public LocalizationKey Text { get; init; }

    /// <summary>Smaller words under them.</summary>
    public LocalizationKey Subtitle { get; init; }
}

/// <summary>Brings the picture closer or farther over the duration, and keeps it there.</summary>
public sealed record ZoomStep : CutsceneStep
{
    /// <summary>The smallest and largest <see cref="Percent"/>.</summary>
    public const int MinPercent = 50, MaxPercent = 300;

    /// <summary>The size of the picture, where 100 is as the game is played.</summary>
    public int Percent { get; init; } = 100;
}

/// <summary>Shakes the picture for the duration. Players who turned shaking off see none.</summary>
public sealed record ShakeStep : CutsceneStep
{
    /// <summary>The hardest shake, in art pixels.</summary>
    public const int MaxPixels = 16;

    /// <summary>How far it shakes at first, in art pixels; it settles as the step ends.</summary>
    public int Pixels { get; init; } = 3;
}

/// <summary>A step of one actor: a picture of a character that only the watchers see.</summary>
public abstract record ActorStep : CutsceneStep
{
    /// <summary>The name the scene calls the actor by.</summary>
    public string Actor { get; init; } = string.Empty;
}

/// <summary>Puts an actor on stage.</summary>
public sealed record AppearStep : ActorStep
{
    /// <summary>The kind of NPC it looks like; none is the watcher's own character.</summary>
    public ContentId<NpcDefinition> Npc { get; init; }

    /// <summary>Where it stands.</summary>
    public TilePosition Tile { get; init; }

    /// <summary>Which way it faces.</summary>
    public Direction Facing { get; init; } = Direction.Down;

    /// <summary>
    /// Whether the real ones of that kind are hidden while it is on stage. The watcher's own character is
    /// always hidden while an actor looks like it.
    /// </summary>
    public bool Replaces { get; init; } = true;
}

/// <summary>Takes an actor off the stage.</summary>
public sealed record LeaveStep : ActorStep;

/// <summary>An actor walks in a straight line to a tile over the duration.</summary>
public sealed record ActorWalkStep : ActorStep
{
    /// <summary>Where to.</summary>
    public TilePosition Tile { get; init; }
}

/// <summary>An actor turns.</summary>
public sealed record TurnStep : ActorStep
{
    /// <summary>Which way.</summary>
    public Direction Facing { get; init; } = Direction.Down;
}

/// <summary>An actor acts once: attacks, casts, flinches or falls.</summary>
public sealed record AnimateStep : ActorStep
{
    /// <summary>What it does.</summary>
    public ActorAnimation Animation { get; init; }
}

/// <summary>An actor plays an animation of its sprite sheet by name, such as a wave.</summary>
public sealed record EmoteStep : ActorStep
{
    /// <summary>The name of the animation.</summary>
    public string Emote { get; init; } = string.Empty;
}

/// <summary>A picture on the screen for the duration, which may move.</summary>
public sealed record PictureStep : CutsceneStep
{
    /// <summary>The image.</summary>
    public AssetId Picture { get; init; }

    /// <summary>Where its middle starts, in thousandths of the screen from the left.</summary>
    public int X { get; init; } = 500;

    /// <summary>Where its middle starts, in thousandths of the screen from the top.</summary>
    public int Y { get; init; } = 500;

    /// <summary>Where its middle ends; none leaves it where it is.</summary>
    public int? ToX { get; init; }

    /// <summary>Where its middle ends, from the top.</summary>
    public int? ToY { get; init; }

    /// <summary>Its size, where 100 is one of its pixels to one pixel of the game.</summary>
    public int Percent { get; init; } = 100;

    /// <summary>How long it takes to appear and to leave, in ticks.</summary>
    public int Fade { get; init; }
}

/// <summary>Plays music until the scene is over.</summary>
public sealed record MusicStep : CutsceneStep
{
    /// <summary>The music.</summary>
    public AssetId Music { get; init; }
}

/// <summary>Plays a sound once.</summary>
public sealed record SoundStep : CutsceneStep
{
    /// <summary>The sound.</summary>
    public AssetId Sound { get; init; }
}

/// <summary>A line someone says, shown for the duration.</summary>
public sealed record DialogueStep : CutsceneStep
{
    /// <summary>Who says it; empty shows the words alone.</summary>
    public LocalizationKey Speaker { get; init; }

    /// <summary>The words.</summary>
    public LocalizationKey Text { get; init; }
}
