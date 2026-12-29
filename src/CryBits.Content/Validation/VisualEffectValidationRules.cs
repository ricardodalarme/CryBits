using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>Reference rules for weather and visual effect definitions.</summary>
internal static class VisualEffectValidationRules
{
    internal static void ValidateWeather(ValidationContext context, WeatherDefinition definition)
    {
        var source = ReferenceRules.Source("weather", definition.Id);

        if (
            definition.Particles is < 0 or > WeatherDefinition.MaxParticles
            || definition.Width is < 1 or > 16
            || definition.Length is < 1 or > 32
            || definition.FallSpeed is < -1000 or > 1000
            || definition.Wind is < -1000 or > 1000
            || definition.Sway is < 0 or > 64
            || definition.Darkness is < 0 or > 100
            || definition.FogOpacity is < 0 or > 100
            || definition.LightningPerMinute is < 0 or > 30
        )
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                "A weather value is out of range; the editor shows the allowed range of each field.",
                source
            );
        }
    }

    internal static void ValidateVisualEffect(ValidationContext context, VisualEffectDefinition definition)
    {
        var source = ReferenceRules.Source("visual effect", definition.Id);
        void Fail(string message) => context.Error(ValidationCodes.InvalidDefinition, message, source);

        if (
            definition.Particles.IsDefaultOrEmpty
            && definition.Pictures.IsDefaultOrEmpty
            && definition.Sound is null
            && definition.LightRadius == 0
            && definition.ShakePixels == 0
            && definition.FlashOpacity == 0
        )
        {
            context.Warning(
                ValidationCodes.InvalidDefinition,
                "This effect shows and plays nothing. Add a picture, particles, a light or a sound.",
                source
            );
        }

        if (definition.Particles.Length > VisualEffectDefinition.MaxParticleGroups)
        {
            Fail(
                FormattableString.Invariant(
                    $"An effect holds at most {VisualEffectDefinition.MaxParticleGroups} groups of particles. Remove some."
                )
            );
        }

        if (definition.SoundDelayMs is < 0 or > VisualEffectParticles.MaxStartMs)
        {
            Fail(FormattableString.Invariant($"The sound delay must be 0 to {VisualEffectParticles.MaxStartMs} ms."));
        }

        void Value(int value, int minimum, int maximum, string field)
        {
            if (value < minimum || value > maximum)
            {
                Fail(FormattableString.Invariant($"'{field}' must be {minimum} to {maximum}."));
            }
        }

        Value(definition.LightRadius, 0, VisualEffectDefinition.MaxLightRadius, "light radius");
        Value(definition.HitStopMs, 0, VisualEffectDefinition.MaxHitStopMs, "hit stop");
        Value(definition.PushPixels, 0, VisualEffectDefinition.MaxPushPixels, "push");
        Value(definition.VictimFlashMs, 0, VisualEffectDefinition.MaxVictimFlashMs, "character flash");
        Value(definition.LightStartMs, 0, VisualEffectParticles.MaxStartMs, "light start");
        Value(definition.LightMs, 0, VisualEffectDefinition.MaxPulseMs, "light time");
        Value(definition.ShakePixels, 0, VisualEffectDefinition.MaxShakePixels, "shake");
        Value(definition.ShakeMs, 50, 1_000, "shake time");
        Value(definition.FlashMs, 80, 1_000, "flash time");
        if (definition.FlashOpacity != 0)
        {
            Value(
                definition.FlashOpacity,
                VisualEffectDefinition.MinFlashOpacity,
                VisualEffectDefinition.MaxFlashOpacity,
                "flash strength"
            );
        }

        ValidatePictures(context, definition, source);

        long alive = 0;
        for (var index = 0; index < definition.Particles.Length; index++)
        {
            var group = definition.Particles[index];
            var row = FormattableString.Invariant($"Particles row {index + 1}");
            void Range(int value, int minimum, int maximum, string field)
            {
                if (value < minimum || value > maximum)
                {
                    Fail(
                        FormattableString.Invariant($"{row}: '{field}' must be {minimum} to {maximum}, but is {value}.")
                    );
                }
            }

            Range(group.Count, 1, VisualEffectParticles.MaxCount, "How many");
            Range(group.LifeMs, VisualEffectParticles.MinLifeMs, VisualEffectParticles.MaxLifeMs, "Life");
            Range(group.StartMs, 0, VisualEffectParticles.MaxStartMs, "Start");
            Range(group.EmitMs, 0, VisualEffectParticles.MaxEmitMs, "Keeps coming");
            Range(group.OffsetX, -VisualEffectParticles.MaxDistance, VisualEffectParticles.MaxDistance, "Right");
            Range(group.OffsetY, -VisualEffectParticles.MaxDistance, VisualEffectParticles.MaxDistance, "Down");
            Range(group.AreaRadius, 0, VisualEffectParticles.MaxDistance, "Start area");
            Range(group.Direction, 0, 359, "Direction");
            Range(group.Spread, 0, 360, "Spread");
            Range(group.Speed, 0, VisualEffectParticles.MaxSpeed, "Speed");
            Range(group.Gravity, -VisualEffectParticles.MaxSpeed, VisualEffectParticles.MaxSpeed, "Gravity");
            Range(group.SizeStart, 1, VisualEffectParticles.MaxSize, "Size");
            Range(group.SizeEnd, 1, VisualEffectParticles.MaxSize, "Size at end");

            // The most that live at once: all of a burst, or those born within one lifetime of a stream.
            alive +=
                group.EmitMs <= 0 || group.EmitMs <= group.LifeMs
                    ? Math.Max(0, group.Count)
                    : ((long)Math.Max(0, group.Count) * Math.Max(0, group.LifeMs) / group.EmitMs) + 1;
        }

        if (alive > VisualEffectDefinition.MaxAliveParticles)
        {
            Fail(
                FormattableString.Invariant(
                    $"The effect has {alive} particles alive at once; the most is {VisualEffectDefinition.MaxAliveParticles}. Lower 'How many' or 'Life'."
                )
            );
        }
    }

    private static void ValidatePictures(ValidationContext context, VisualEffectDefinition definition, string source)
    {
        if (definition.Pictures.Length > VisualEffectDefinition.MaxPictures)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                FormattableString.Invariant(
                    $"An effect holds at most {VisualEffectDefinition.MaxPictures} pictures. Remove some."
                ),
                source
            );
        }

        for (var index = 0; index < definition.Pictures.Length; index++)
        {
            var picture = definition.Pictures[index];
            var row = FormattableString.Invariant($"Pictures row {index + 1}");
            void Range(int value, int minimum, int maximum, string field)
            {
                if (value < minimum || value > maximum)
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant($"{row}: '{field}' must be {minimum} to {maximum}."),
                        source
                    );
                }
            }

            const int Far = VisualEffectParticles.MaxDistance;
            Range(picture.Columns, 1, VisualEffectPicture.MaxGrid, "columns");
            Range(picture.Rows, 1, VisualEffectPicture.MaxGrid, "rows");
            Range(picture.FrameMs, VisualEffectPicture.MinFrameMs, VisualEffectPicture.MaxFrameMs, "frame time");
            Range(picture.StartMs, 0, VisualEffectParticles.MaxStartMs, "start");
            Range(picture.DurationMs, 0, VisualEffectPicture.MaxDurationMs, "duration");
            Range(picture.OffsetX, -Far, Far, "right");
            Range(picture.OffsetY, -Far, Far, "down");
            Range(
                picture.ScalePercent,
                VisualEffectPicture.MinScalePercent,
                VisualEffectPicture.MaxScalePercent,
                "size"
            );
        }
    }
}
