using CryBits.Content.Assets;
using CryBits.Content.Definitions.Cutscenes;

namespace CryBits.Content.Validation;

/// <summary>Reference rules for cutscene definitions.</summary>
internal static class CutsceneValidationRules
{
    internal static void ValidateCutscene(ValidationContext context, CutsceneDefinition definition)
    {
        var source = ReferenceRules.Source("cutscene", definition.Id);
        void Fail(string message) => context.Error(ValidationCodes.InvalidDefinition, message, source);

        if (definition.Steps.IsDefaultOrEmpty)
        {
            Fail("The cutscene has no steps. Add one, such as a camera move.");
            return;
        }

        if (definition.Steps.Length > CutsceneDefinition.MaxSteps)
        {
            Fail(FormattableString.Invariant($"A cutscene has at most {CutsceneDefinition.MaxSteps} steps."));
        }

        for (var index = 0; index < definition.Steps.Length; index++)
        {
            var step = definition.Steps[index];
            // Counted from one, as the editor numbers its rows.
            var at = FormattableString.Invariant($"Step {index + 1} ");
            if (step.At < 0 || step.Duration < 0 || (long)step.At + step.Duration > CutsceneDefinition.MaxTicks)
            {
                Fail(at + FormattableString.Invariant($"starts and ends within {CutsceneDefinition.MaxTicks} ticks."));
            }

            if (
                step is CameraStep { Focus: CameraFocus.Npc } camera
                && !context.Definitions.Npcs.TryGet(camera.Npc, out _)
            )
            {
                Fail(at + "looks at an NPC that does not exist.");
            }

            if (step is TitleStep { Text.IsEmpty: true } or DialogueStep { Text.IsEmpty: true })
            {
                Fail(at + "shows no words.");
            }

            if (step is ZoomStep { Percent: < ZoomStep.MinPercent or > ZoomStep.MaxPercent })
            {
                Fail(
                    at
                        + FormattableString.Invariant(
                            $"zooms between {ZoomStep.MinPercent} and {ZoomStep.MaxPercent} percent."
                        )
                );
            }

            if (step is ShakeStep { Pixels: < 1 or > ShakeStep.MaxPixels })
            {
                Fail(at + FormattableString.Invariant($"shakes by 1 to {ShakeStep.MaxPixels} pixels."));
            }

            if (step is AppearStep { Npc.IsEmpty: false } appear && !context.Definitions.Npcs.TryGet(appear.Npc, out _))
            {
                Fail(at + "brings on an NPC that does not exist.");
            }

            var actor = step switch
            {
                AppearStep => null,
                ActorStep acting => acting.Actor,
                CameraStep { Focus: CameraFocus.Actor } looking => looking.Actor,
                _ => null,
            };
            if (
                step is AppearStep { Actor: null or "" }
                || (
                    actor is not null
                    && !definition.Steps.OfType<AppearStep>().Any(one => one.Actor == actor && one.At <= step.At)
                )
            )
            {
                Fail(at + "names an actor that has not appeared by then. Give an 'appear' step first.");
            }

            if (step is EmoteStep { Emote: null or "" })
            {
                Fail(at + "needs the name of an animation.");
            }

            if (
                step
                is PictureStep { Picture.IsEmpty: true }
                    or MusicStep { Music.IsEmpty: true }
                    or SoundStep { Sound.IsEmpty: true }
            )
            {
                Fail(at + "needs a file from the game's assets.");
            }

            var (file, kind) = step switch
            {
                PictureStep picture => (picture.Picture, AssetKind.Texture),
                MusicStep music => (music.Music, AssetKind.Music),
                SoundStep sound => (sound.Sound, AssetKind.Sound),
                _ => (default, default),
            };
            if (!file.IsEmpty && context.Assets.TryGet(file, out var asset) && asset.Kind != kind)
            {
                Fail(at + FormattableString.Invariant($"needs a {kind} file."));
            }

            if (step is PictureStep { Percent: < 1 or > 1000 })
            {
                Fail(at + "shows a picture at 1 to 1000 percent.");
            }
        }

        if (definition.Length() == 0)
        {
            Fail("The cutscene takes no time. Give a step a duration.");
        }
    }
}
