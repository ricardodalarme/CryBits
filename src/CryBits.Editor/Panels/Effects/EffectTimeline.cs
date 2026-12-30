using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using Nox.Avalonia.Timeline;

namespace CryBits.Editor.Panels.Effects;

/// <summary>A new time for one part of an effect.</summary>
/// <param name="List">The list the part is a row of, or <see langword="null"/> for fields of the effect.</param>
/// <param name="Row">The row.</param>
/// <param name="StartField">The field its start is in, or <see langword="null"/> when it always starts at once.</param>
/// <param name="Start">The new start.</param>
/// <param name="LengthField">The field its length is in, or <see langword="null"/> for an instant.</param>
/// <param name="Length">The new value of that field.</param>
internal sealed record EffectTiming(
    string? List,
    int Row,
    string? StartField,
    int Start,
    string? LengthField,
    int Length
);

/// <summary>What a clip on an effect's time line stands for.</summary>
/// <param name="Part">The part it shows.</param>
/// <param name="Start">When it starts, in milliseconds.</param>
/// <param name="Commit">Writes a new start and length, in milliseconds, or <see langword="null"/> for a fixed clip.</param>
internal sealed record EffectClip(EffectPartId Part, int Start, Action<int, int>? Commit);

/// <summary>The parts of a visual effect as tracks against the time of one play.</summary>
internal static class EffectTimeline
{
    /// <summary>One clip for every part that has a moment, tagged with an <see cref="EffectClip"/>.</summary>
    internal static List<TimelineClip> Clips(
        VisualEffectDefinition effect,
        Func<AssetId, string> file,
        Action<EffectTiming> retime
    )
    {
        var clips = new List<TimelineClip>();

        // A drag changes either the start or the length; what the format has no field for stays where it is.
        (TimelineLimits, Action<int, int>) Timing(
            string? list,
            int row,
            string? startField,
            int latest,
            string? lengthField,
            int shortest = 0,
            int longest = 0,
            int lead = 0
        ) =>
            (
                new TimelineLimits(
                    TimeSpan.Zero,
                    Ms(startField is null ? 0 : latest),
                    Ms(shortest),
                    Ms(lengthField is null ? shortest : longest)
                ),
                (start, length) => retime(new EffectTiming(list, row, startField, start, lengthField, length - lead))
            );
        void Add(
            EffectPartId part,
            string name,
            string label,
            int start,
            int length,
            TimelineTone tone,
            (TimelineLimits Limits, Action<int, int> Commit)? timing = null
        ) =>
            clips.Add(
                new TimelineClip(name, label, Ms(start), Ms(length))
                {
                    Name = name,
                    Tone = tone,
                    Limits = timing?.Limits,
                    Tag = new EffectClip(part, start, timing?.Commit),
                }
            );

        for (var index = 0; index < effect.Pictures.Length; index++)
        {
            var picture = effect.Pictures[index];
            Add(
                new(EffectPartKind.Picture, index),
                FormattableString.Invariant($"Picture {index + 1}"),
                FormattableString.Invariant($"{file(picture.Picture)} {picture.Columns}×{picture.Rows}"),
                picture.StartMs,
                picture.ShownMs,
                TimelineTone.Accent,
                Timing(
                    "Pictures",
                    index,
                    "StartMs",
                    VisualEffectPicture.MaxDurationMs,
                    "DurationMs",
                    1,
                    VisualEffectPicture.MaxDurationMs
                )
            );
        }

        for (var index = 0; index < effect.Particles.Length; index++)
        {
            var group = effect.Particles[index];
            Add(
                new(EffectPartKind.Particles, index),
                FormattableString.Invariant($"Particles {index + 1}"),
                FormattableString.Invariant($"{group.Count} · emit {group.EmitMs} ms"),
                group.StartMs,
                group.EmitMs + group.LifeMs,
                TimelineTone.Warning,
                // It lasts as long as pieces keep coming plus the life of the last one.
                Timing(
                    "Particles",
                    index,
                    "StartMs",
                    VisualEffectParticles.MaxStartMs,
                    "EmitMs",
                    group.LifeMs,
                    group.LifeMs + VisualEffectParticles.MaxEmitMs,
                    group.LifeMs
                )
            );
        }

        if (effect.Sound is { } sound)
        {
            Add(
                new(EffectPartKind.Sound),
                "Sound",
                file(sound),
                effect.SoundDelayMs,
                0,
                TimelineTone.Neutral,
                Timing(null, 0, "SoundDelayMs", 10_000, null)
            );
        }

        if (effect.HitStopMs > 0)
        {
            Add(
                new(EffectPartKind.Hit),
                "Hit stop",
                FormattableString.Invariant($"stop {effect.HitStopMs} ms"),
                0,
                effect.HitStopMs,
                default,
                Timing(null, 0, null, 0, "HitStopMs", 1, VisualEffectDefinition.MaxHitStopMs)
            );
        }

        if (effect.VictimFlashMs > 0)
        {
            Add(
                new(EffectPartKind.Hit),
                "Character flash",
                "character flashes",
                0,
                effect.VictimFlashMs,
                default,
                Timing(null, 0, null, 0, "VictimFlashMs", 1, VisualEffectDefinition.MaxVictimFlashMs)
            );
        }

        if (effect.PushPixels > 0)
        {
            Add(
                new(EffectPartKind.Hit),
                "Push",
                FormattableString.Invariant($"push {effect.PushPixels} px"),
                0,
                0,
                default
            );
        }

        if (effect.LightRadius > 0)
        {
            Add(
                new(EffectPartKind.Light),
                "Light",
                FormattableString.Invariant($"r {effect.LightRadius}{(effect.LightFlickers ? ", flicker" : "")}"),
                effect.LightStartMs,
                effect.LightMs,
                TimelineTone.Success,
                Timing(null, 0, "LightStartMs", 10_000, "LightMs", 1, 10_000)
            );
        }

        if (effect.ShakePixels > 0)
        {
            Add(
                new(EffectPartKind.Screen),
                "Shake",
                FormattableString.Invariant($"shake {effect.ShakePixels} px"),
                0,
                effect.ShakeMs,
                TimelineTone.Error,
                Timing(null, 0, null, 0, "ShakeMs", 50, 1000)
            );
        }

        if (effect.FlashOpacity > 0)
        {
            Add(
                new(EffectPartKind.Screen),
                "Flash",
                "flash",
                0,
                effect.FlashMs,
                TimelineTone.Error,
                Timing(null, 0, null, 0, "FlashMs", 80, 1000)
            );
        }

        return clips;
    }

    /// <summary>The fixed tracks, filled from <see cref="Clips"/> by the name of each part.</summary>
    internal static List<TimelineTrack> Tracks(IReadOnlyList<TimelineClip> clips)
    {
        TimelineTrack Track(string name, params string[] parts) =>
            new(
                name,
                name,
                [.. clips.Where(clip => parts.Any(part => clip.Id.StartsWith(part, StringComparison.Ordinal)))]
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

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);
}
