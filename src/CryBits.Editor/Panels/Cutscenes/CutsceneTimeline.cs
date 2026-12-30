using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Editor.Ui.Timeline;
using CryBits.Rendering.Cutscenes;

namespace CryBits.Editor.Panels.Cutscenes;

/// <summary>The steps of a scene as tracks: what moves the camera, the screen, the actors and the rest.</summary>
internal static class CutsceneTimeline
{
    // The narrowest a clip is drawn, as a share of the whole.
    private const double Shortest = 0.08;

    /// <summary>One clip per step, in the order of the steps.</summary>
    internal static List<TimelineClip> Clips(
        IReadOnlyList<CutsceneStep> steps,
        int selected,
        Func<LocalizationKey, string> words,
        Func<AssetId, string> file,
        Func<CutsceneStep, string> npc,
        Action<int> select,
        Action<int, int, int> retime
    ) =>
        [
            .. steps.Select(
                (step, index) =>
                    new TimelineClip(
                        FormattableString.Invariant($"Step {index + 1}: {Kind(step)}"),
                        Label(step, words, file, npc),
                        step.At,
                        step.Duration,
                        FormattableString.Invariant($"{step.At}–{(long)step.At + step.Duration}"),
                        Tone(step),
                        index == selected,
                        new RelayCommand(() => select(index))
                    )
                    {
                        // A step starts and ends within the longest scene.
                        Edit = new TimelineEdit(
                            0,
                            CutsceneDefinition.MaxTicks - step.Duration,
                            0,
                            CutsceneDefinition.MaxTicks - step.At,
                            (start, length) => retime(index, (int)Math.Round(start), (int)Math.Round(length))
                        ),
                    }
            ),
        ];

    /// <summary>The fixed tracks, filled from <see cref="Clips"/>.</summary>
    internal static List<TimelineTrack> Tracks(
        IReadOnlyList<CutsceneStep> steps,
        IReadOnlyList<TimelineClip> clips,
        double span
    )
    {
        TimelineTrack Track(string name, Func<CutsceneStep, bool> takes) =>
            TimelineTrack.Packed(name, clips.Where((_, index) => takes(steps[index])), span * Shortest);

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

    /// <summary>A time in ticks, in seconds.</summary>
    internal static string Seconds(double ticks) =>
        FormattableString.Invariant($"{ticks / CutsceneStage.TicksPerSecond:0.0}s");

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
