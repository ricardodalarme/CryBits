using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Editor.Ui.Timeline;

namespace CryBits.Editor.Panels.Effects;

/// <summary>The parts of a visual effect as tracks against the time of one play.</summary>
internal static class EffectTimeline
{
    // The narrowest a clip is drawn, as a share of the whole.
    private const double Shortest = 0.08;

    /// <summary>One clip for every part that has a moment.</summary>
    internal static List<TimelineClip> Clips(
        VisualEffectDefinition effect,
        Func<AssetId, string> file,
        Action<double> seek
    )
    {
        var clips = new List<TimelineClip>();
        void Add(string name, string label, int start, int length, TimelineTone tone) =>
            clips.Add(
                new TimelineClip(
                    name,
                    label,
                    start,
                    length,
                    FormattableString.Invariant($"{start}–{start + length} ms"),
                    tone,
                    false,
                    new RelayCommand(() => seek(start))
                )
            );

        for (var index = 0; index < effect.Pictures.Length; index++)
        {
            var picture = effect.Pictures[index];
            Add(
                FormattableString.Invariant($"Picture {index + 1}"),
                FormattableString.Invariant($"{file(picture.Picture)} {picture.Columns}×{picture.Rows}"),
                picture.StartMs,
                picture.ShownMs,
                TimelineTone.Accent
            );
        }

        for (var index = 0; index < effect.Particles.Length; index++)
        {
            var group = effect.Particles[index];
            Add(
                FormattableString.Invariant($"Particles {index + 1}"),
                FormattableString.Invariant($"{group.Count} · emit {group.EmitMs} ms"),
                group.StartMs,
                group.EmitMs + group.LifeMs,
                TimelineTone.Warning
            );
        }

        if (effect.Sound is { } sound)
        {
            Add("Sound", file(sound), effect.SoundDelayMs, 0, TimelineTone.Neutral);
        }

        if (effect.HitStopMs > 0)
        {
            Add("Hit stop", FormattableString.Invariant($"stop {effect.HitStopMs} ms"), 0, effect.HitStopMs, default);
        }

        if (effect.VictimFlashMs > 0)
        {
            Add("Character flash", "character flashes", 0, effect.VictimFlashMs, default);
        }

        if (effect.PushPixels > 0)
        {
            Add("Push", FormattableString.Invariant($"push {effect.PushPixels} px"), 0, 0, default);
        }

        if (effect.LightRadius > 0)
        {
            Add(
                "Light",
                FormattableString.Invariant($"r {effect.LightRadius}{(effect.LightFlickers ? ", flicker" : "")}"),
                effect.LightStartMs,
                effect.LightMs,
                TimelineTone.Success
            );
        }

        if (effect.ShakePixels > 0)
        {
            Add(
                "Shake",
                FormattableString.Invariant($"shake {effect.ShakePixels} px"),
                0,
                effect.ShakeMs,
                TimelineTone.Error
            );
        }

        if (effect.FlashOpacity > 0)
        {
            Add("Flash", "flash", 0, effect.FlashMs, TimelineTone.Error);
        }

        return clips;
    }

    /// <summary>The fixed tracks, filled from <see cref="Clips"/> by the name of each part.</summary>
    internal static List<TimelineTrack> Tracks(IReadOnlyList<TimelineClip> clips, double span)
    {
        TimelineTrack Track(string name, params string[] parts) =>
            TimelineTrack.Packed(
                name,
                clips.Where(clip => parts.Any(part => clip.Name.StartsWith(part, StringComparison.Ordinal))),
                span * Shortest
            );

        return
        [
            Track("Picture", "Picture"),
            Track("Particles", "Particles"),
            Track("Sound", "Sound"),
            Track("Hit feel", "Hit stop", "Character flash", "Push"),
            Track("Light", "Light"),
            Track("Screen", "Shake", "Flash"),
        ];
    }

    /// <summary>A time in milliseconds, in seconds.</summary>
    internal static string Seconds(double ms) => FormattableString.Invariant($"{ms / 1000:0.00}s");
}
