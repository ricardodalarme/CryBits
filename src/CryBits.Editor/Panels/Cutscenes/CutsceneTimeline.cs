using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Rendering.Cutscenes;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Panels.Cutscenes;

/// <summary>The steps of a scene as tracks: what moves the camera, the screen, the actors and the rest.</summary>
internal static class CutsceneTimeline
{
    /// <summary>One clip per step, in the order of the steps, each tagged with its place.</summary>
    internal static List<TimelineClip> Clips(
        IReadOnlyList<CutsceneStep> steps,
        Func<LocalizationKey, string> words,
        Func<AssetId, string> file,
        Func<CutsceneStep, string> npc
    ) =>
        [
            .. steps.Select(
                (step, index) =>
                {
                    var name = FormattableString.Invariant($"Step {index + 1}: {Kind(step)}");
                    return new TimelineClip(name, Label(step, words, file, npc), Time(step.At), Time(step.Duration))
                    {
                        Name = name,
                        Tag = index,
                        Tone = Tone(step),
                        // A step starts and ends within the longest scene.
                        Limits = new TimelineLimits(
                            TimeSpan.Zero,
                            Time(CutsceneDefinition.MaxTicks - step.Duration),
                            TimeSpan.Zero,
                            Time(CutsceneDefinition.MaxTicks - step.At)
                        ),
                    };
                }
            ),
        ];

    /// <summary>The fixed tracks, filled from <see cref="Clips"/>.</summary>
    internal static List<TimelineTrack> Tracks(IReadOnlyList<CutsceneStep> steps, IReadOnlyList<TimelineClip> clips)
    {
        TimelineTrack Track(string name, Func<CutsceneStep, bool> takes) =>
            new(name, name, [.. clips.Where((_, index) => takes(steps[index]))]);

        return
        [
            Track("Camera", static step => step is CameraStep or ZoomStep or ShakeStep),
            Track("Screen", static step => step is FadeStep or BarsStep or TitleStep),
            Track("Actors", static step => step is ActorStep),
            Track("Picture", static step => step is PictureStep),
            Track("Audio", static step => step is MusicStep or SoundStep),
            Track("Dialogue", static step => step is DialogueStep),
        ];
    }

    /// <summary>A number of ticks as a time.</summary>
    internal static TimeSpan Time(double ticks) => TimeSpan.FromSeconds(ticks / CutsceneStage.TicksPerSecond);

    /// <summary>The nearest tick to a time.</summary>
    internal static int Ticks(TimeSpan time) => (int)Math.Round(time.TotalSeconds * CutsceneStage.TicksPerSecond);

    private static string Kind(CutsceneStep step)
    {
        var name = step switch
        {
            ActorWalkStep => "Walk",
            _ => step.GetType().Name.Replace("Step", string.Empty, StringComparison.Ordinal),
        };
        return step is ActorStep { Actor.Length: > 0 } acting ? name + " " + acting.Actor : name;
    }

    private static string Label(
        CutsceneStep step,
        Func<LocalizationKey, string> words,
        Func<AssetId, string> file,
        Func<CutsceneStep, string> npc
    ) =>
        step switch
        {
            CameraStep { Focus: CameraFocus.Npc } => npc(step),
            CameraStep { Focus: CameraFocus.Tile } camera => FormattableString.Invariant(
                $"Tile {camera.Tile.X}, {camera.Tile.Y}"
            ),
            CameraStep { Focus: CameraFocus.Actor } camera => camera.Actor,
            CameraStep => "Player",
            ZoomStep zoom => FormattableString.Invariant($"Zoom {zoom.Percent}%"),
            ShakeStep shake => FormattableString.Invariant($"Shake {shake.Pixels} px"),
            FadeStep fade => fade.Out ? "Fade out" : "Fade in",
            BarsStep bars => bars.Hide ? "Bars go" : "Black bars",
            TitleStep title => words(title.Text) is { Length: > 0 } text ? text : "Title",
            ActorStep actor => Kind(actor),
            PictureStep picture => file(picture.Picture),
            MusicStep music => "Music: " + file(music.Music),
            SoundStep sound => file(sound.Sound),
            DialogueStep line => words(line.Text) is { Length: > 0 } text ? text : "Line",
        };

    private static TimelineTone Tone(CutsceneStep step) =>
        step switch
        {
            CameraStep or ZoomStep or ShakeStep => TimelineTone.Accent,
            ActorStep => TimelineTone.Success,
            PictureStep or DialogueStep => TimelineTone.Warning,
            MusicStep or SoundStep => TimelineTone.Error,
            _ => TimelineTone.Neutral,
        };
}
