using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Rendering.Cutscenes;

/// <summary>An actor at one moment of a scene.</summary>
/// <param name="Name">The name the scene calls it by.</param>
/// <param name="Npc">The kind of NPC it looks like; empty for the watcher's own character.</param>
/// <param name="At">Where it is.</param>
/// <param name="Facing">Which way it faces.</param>
/// <param name="Replaces">Whether the real ones it stands for are hidden.</param>
public readonly record struct ActorPose(
    string Name,
    ContentId<NpcDefinition> Npc,
    WorldPosition At,
    Direction Facing,
    bool Replaces
)
{
    /// <summary>Whether it is walking.</summary>
    public bool Walking { get; init; }

    /// <summary>How far it has walked, in world units, which picks the picture of its step.</summary>
    public long Walked { get; init; }

    /// <summary>What it last did once, if anything.</summary>
    public ActorAnimation? Animation { get; init; }

    /// <summary>The ticks since <see cref="Animation"/> started.</summary>
    public double AnimationAge { get; init; }

    /// <summary>The animation it last played by name, or empty.</summary>
    public string Emote { get; init; } = string.Empty;

    /// <summary>The ticks since <see cref="Emote"/> started.</summary>
    public double EmoteAge { get; init; }
}

/// <summary>
/// What a cutscene looks like at one moment. It keeps nothing, so the game and the editor's preview show the
/// same picture at any point of the time line.
/// </summary>
public static class CutsceneStage
{
    /// <summary>The rate of a scene's time line.</summary>
    public const int TicksPerSecond = 30;

    // The share of the screen each black bar covers, in thousandths.
    private const int BarPerMille = 110;

    /// <summary>Where the camera looks.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="ticks">How far into it.</param>
    /// <param name="player">Where the watcher is.</param>
    /// <param name="locate">
    /// Finds what a step looks at, or <see langword="null"/> when it is not there; the camera then stays.
    /// </param>
    public static WorldPosition Camera(
        CutsceneDefinition scene,
        double ticks,
        WorldPosition player,
        Func<CameraStep, WorldPosition?> locate
    )
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(locate);

        var steps = scene.Steps.OfType<CameraStep>().Where(step => step.At <= ticks).OrderBy(step => step.At).ToArray();
        var at = player;
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            var target = step.Focus switch
            {
                CameraFocus.Player => player,
                CameraFocus.Tile => Centre(step.Tile),
                CameraFocus.Actor => Actors(scene, ticks)
                    .Where(actor => actor.Name == step.Actor)
                    .Select(static actor => (WorldPosition?)actor.At)
                    .FirstOrDefault()
                    ?? at,
                _ => locate(step) ?? at,
            };
            var until = index + 1 < steps.Length ? steps[index + 1].At : ticks;
            var done = Eased(Progress(step, until));
            at = new WorldPosition(
                at.X + (int)Math.Round((target.X - at.X) * done),
                at.Y + (int)Math.Round((target.Y - at.Y) * done)
            );
        }

        return at;
    }

    /// <summary>How large the picture is, where 100 is as the game is played.</summary>
    public static double Zoom(CutsceneDefinition scene, double ticks)
    {
        ArgumentNullException.ThrowIfNull(scene);

        var steps = scene.Steps.OfType<ZoomStep>().Where(step => step.At <= ticks).OrderBy(step => step.At).ToArray();
        double percent = 100;
        for (var index = 0; index < steps.Length; index++)
        {
            var until = index + 1 < steps.Length ? steps[index + 1].At : ticks;
            percent += (steps[index].Percent - percent) * Eased(Progress(steps[index], until));
        }

        return percent;
    }

    /// <summary>How far the picture is off its place while it shakes, in art pixels.</summary>
    public static (int X, int Y) Shake(CutsceneDefinition scene, double ticks)
    {
        ArgumentNullException.ThrowIfNull(scene);

        if (Last<ShakeStep>(scene, ticks) is not { } shake || ticks >= shake.At + shake.Duration)
        {
            return default;
        }

        var reach = shake.Pixels * (1 - Progress(shake, ticks));
        return ((int)Math.Round(Math.Sin(ticks * 2.9) * reach), (int)Math.Round(Math.Cos(ticks * 3.7) * reach));
    }

    /// <summary>Who is on stage, and what each is doing.</summary>
    public static IReadOnlyList<ActorPose> Actors(CutsceneDefinition scene, double ticks)
    {
        ArgumentNullException.ThrowIfNull(scene);

        // Steps of the same moment keep the order they were written in.
        var steps = scene.Steps.OfType<ActorStep>().Where(step => step.At <= ticks).OrderBy(step => step.At).ToArray();
        var cast = new List<ActorPose>();
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            var found = cast.FindIndex(actor => actor.Name == step.Actor);
            if (step is AppearStep appear)
            {
                var pose = new ActorPose(appear.Actor, appear.Npc, Centre(appear.Tile), appear.Facing, appear.Replaces);
                if (found < 0)
                {
                    cast.Add(pose);
                }
                else
                {
                    cast[found] = pose;
                }

                continue;
            }

            if (found < 0)
            {
                continue;
            }

            var actor = cast[found];
            var age = ticks - step.At;
            switch (step)
            {
                case LeaveStep:
                    cast.RemoveAt(found);
                    continue;
                case TurnStep turn:
                    actor = actor with { Facing = turn.Facing };
                    break;
                case AnimateStep animate:
                    actor = actor with { Animation = animate.Animation, AnimationAge = age };
                    break;
                case EmoteStep emote:
                    actor = actor with { Emote = emote.Emote, EmoteAge = age };
                    break;
                case ActorWalkStep walk:
                    // A later walk starts from wherever this one had got to.
                    var next = steps
                        .Skip(index + 1)
                        .OfType<ActorWalkStep>()
                        .FirstOrDefault(other => other.Actor == walk.Actor);
                    var done = Progress(walk, next?.At ?? ticks);
                    var from = actor.At;
                    var to = Centre(walk.Tile);
                    var (dx, dy) = (to.X - from.X, to.Y - from.Y);
                    var at = new WorldPosition(
                        from.X + (int)Math.Round(dx * done),
                        from.Y + (int)Math.Round(dy * done)
                    );
                    var walking = next is null && done < 1 && (dx != 0 || dy != 0);
                    actor = actor with
                    {
                        At = at,
                        Facing =
                            (dx, dy) == (0, 0) ? actor.Facing
                            : Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? Direction.Right : Direction.Left)
                            : dy > 0 ? Direction.Down
                            : Direction.Up,
                        Walking = walking,
                        Walked = actor.Walked + (long)(Math.Sqrt(((double)dx * dx) + ((double)dy * dy)) * done),
                    };
                    break;
            }

            cast[found] = actor;
        }

        return cast;
    }

    /// <summary>The animation an actor is playing instead of standing, if any.</summary>
    /// <param name="actor">The actor.</param>
    /// <param name="now">The animation clock of whoever draws it.</param>
    /// <param name="ticksPerSecond">The rate of that clock.</param>
    public static CharacterAnimationCue? Cue(in ActorPose actor, ulong now, int ticksPerSecond)
    {
        if (actor.Walking)
        {
            return null;
        }

        // When something that many scene ticks old started, on that clock.
        ulong Since(double age) => unchecked(now - (ulong)(age * ticksPerSecond / TicksPerSecond));

        if (actor.Emote.Length > 0)
        {
            return new CharacterAnimationCue(CharacterAnimation.Idle, 0)
            {
                Emote = actor.Emote,
                EmoteStartTick = Since(actor.EmoteAge),
            };
        }

        return actor.Animation is { } animation
            ? new CharacterAnimationCue(
                animation switch
                {
                    ActorAnimation.Attack => CharacterAnimation.Attack,
                    ActorAnimation.Cast => CharacterAnimation.Cast,
                    ActorAnimation.Hurt => CharacterAnimation.Hurt,
                    _ => CharacterAnimation.Death,
                },
                Since(actor.AnimationAge)
            )
            : null;
    }

    /// <summary>The line being said, if any.</summary>
    public static DialogueStep? Line(CutsceneDefinition scene, double ticks)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Last<DialogueStep>(scene, ticks) is { } line && ticks < line.At + line.Duration ? line : null;
    }

    /// <summary>The sound and music steps that begin after one moment and by another.</summary>
    public static IEnumerable<CutsceneStep> Heard(CutsceneDefinition scene, double after, double by)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return scene
            .Steps.Where(step => step is SoundStep or MusicStep && step.At > after && step.At <= by)
            .OrderBy(step => step.At);
    }

    /// <summary>Adds the fade, the pictures and the black bars, in screen pixels.</summary>
    /// <param name="into">The list.</param>
    /// <param name="scene">The scene.</param>
    /// <param name="ticks">How far into it.</param>
    /// <param name="width">The screen width.</param>
    /// <param name="height">The screen height.</param>
    /// <param name="sizeOf">The size of an image, without which no picture is drawn.</param>
    /// <param name="scale">How many screen pixels one pixel of the game covers.</param>
    public static void AddCurtains(
        DrawListBuilder into,
        CutsceneDefinition scene,
        double ticks,
        int width,
        int height,
        Func<AssetId, (int Width, int Height)?>? sizeOf = null,
        int scale = 1
    )
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(scene);

        if (Last<FadeStep>(scene, ticks) is { } fade)
        {
            var done = Progress(fade, ticks);
            var alpha = (byte)Math.Round(255 * (fade.Out ? done : 1 - done));
            if (alpha > 0)
            {
                into.Add(
                    new DrawQuad(new RectF(0, 0, width, height), new Rgba(0, 0, 0, alpha), SceneLayers.Overlays, 0)
                );
            }
        }

        foreach (var picture in scene.Steps.OfType<PictureStep>())
        {
            var since = ticks - picture.At;
            if (since < 0 || since >= picture.Duration || sizeOf?.Invoke(picture.Picture) is not { } size)
            {
                continue;
            }

            var moved = Eased(Progress(picture, ticks));
            var x = picture.X + (((picture.ToX ?? picture.X) - picture.X) * moved);
            var y = picture.Y + (((picture.ToY ?? picture.Y) - picture.Y) * moved);
            var wide = size.Width * scale * picture.Percent / 100.0;
            var high = size.Height * scale * picture.Percent / 100.0;
            var shown =
                picture.Fade <= 0 ? 1 : Math.Clamp(Math.Min(since, picture.Duration - since) / picture.Fade, 0, 1);
            into.Add(
                new DrawSprite(
                    picture.Picture,
                    new RectF(
                        (float)Math.Round((width * x / 1000.0) - (wide / 2)),
                        (float)Math.Round((height * y / 1000.0) - (high / 2)),
                        (float)Math.Round(wide),
                        (float)Math.Round(high)
                    ),
                    null,
                    SceneLayers.Overlays,
                    1,
                    new Rgba(255, 255, 255, (byte)Math.Round(255 * shown)),
                    SpriteFlip.None
                )
            );
        }

        if (Last<BarsStep>(scene, ticks) is { } bars)
        {
            var done = Eased(Progress(bars, ticks));
            var tall = (int)Math.Round(height * BarPerMille / 1000.0 * (bars.Hide ? 1 - done : done));
            if (tall > 0)
            {
                var black = new Rgba(0, 0, 0, 255);
                into.Add(new DrawQuad(new RectF(0, 0, width, tall), black, SceneLayers.Overlays, 2));
                into.Add(new DrawQuad(new RectF(0, height - tall, width, tall), black, SceneLayers.Overlays, 2));
            }
        }
    }

    /// <summary>
    /// Adds the titles of the moment, in the units of a camera that draws text large.
    /// </summary>
    /// <param name="into">The list.</param>
    /// <param name="scene">The scene.</param>
    /// <param name="ticks">How far into it.</param>
    /// <param name="width">The screen width in those units.</param>
    /// <param name="height">The screen height in those units.</param>
    /// <param name="font">The font.</param>
    /// <param name="lineHeight">Its line height.</param>
    /// <param name="words">Reads a text key.</param>
    public static void AddTitles(
        DrawListBuilder into,
        CutsceneDefinition scene,
        double ticks,
        int width,
        int height,
        AssetId font,
        int lineHeight,
        Func<LocalizationKey, string> words
    )
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(words);

        var row = 0;
        foreach (var step in scene.Steps.OfType<TitleStep>())
        {
            if (ticks < step.At || ticks >= step.At + step.Duration)
            {
                continue;
            }

            Add(words(step.Text), new Rgba(255, 255, 255, 255));
            if (!step.Subtitle.IsEmpty)
            {
                Add(words(step.Subtitle), new Rgba(255, 220, 140, 255));
            }
        }

        void Add(string text, Rgba color)
        {
            var top = (height * 2 / 3) + (row++ * (lineHeight + 4));
            into.Add(
                new DrawText(
                    font,
                    text,
                    new PointF((width / 2) + 1, top + 1),
                    new Rgba(0, 0, 0, 220),
                    SceneLayers.Overlays,
                    2,
                    TextAlign.Center
                )
            );
            into.Add(
                new DrawText(font, text, new PointF(width / 2, top), color, SceneLayers.Overlays, 3, TextAlign.Center)
            );
        }
    }

    private static T? Last<T>(CutsceneDefinition scene, double ticks)
        where T : CutsceneStep => scene.Steps.OfType<T>().Where(step => step.At <= ticks).MaxBy(step => step.At);

    private static double Progress(CutsceneStep step, double ticks) =>
        step.Duration <= 0 ? 1 : Math.Clamp((ticks - step.At) / step.Duration, 0, 1);

    // Starts and stops gently, as a camera does.
    private static double Eased(double done) => done * done * (3 - (2 * done));

    private static WorldPosition Centre(TilePosition tile) =>
        new(
            (tile.X * WorldUnits.PerTile) + (WorldUnits.PerTile / 2),
            (tile.Y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2)
        );
}
