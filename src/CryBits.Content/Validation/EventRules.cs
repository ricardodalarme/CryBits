using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;

namespace CryBits.Content.Validation;

/// <summary>Checks map events and the places maps put them.</summary>
internal static class EventRules
{
    internal static void Validate(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Events.All)
        {
            var source = ValidationSources.Definition("event", definition.Id.Value);
            void Fail(string message) => context.Error(ValidationCodes.InvalidEvent, message, source);

            if (definition.Pages.Length is 0 or > EventDefinition.MaxPages)
            {
                Fail(FormattableString.Invariant($"An event needs 1 to {EventDefinition.MaxPages} pages."));
            }

            for (var index = 0; index < definition.Pages.Length; index++)
            {
                var page = definition.Pages[index];
                var path = FormattableString.Invariant($"pages[{index}]");
                ConditionRules.Validate(context, page.Conditions, source, path + ".conditions");
                if (!page.Picture.IsEmpty
                    && (!context.Snapshot.Assets.TryGet(page.Picture, out var asset) || asset.Kind != AssetKind.Texture))
                {
                    Fail($"The field '{path}.picture' must name a texture in assets.json.");
                }

                var count = 0;
                Commands(context, page.Commands, source, path + ".commands", 0, ref count);
                if (count > EventDefinition.MaxCommands)
                {
                    Fail(FormattableString.Invariant(
                        $"The page '{path}' has more than {EventDefinition.MaxCommands} commands."));
                }
            }
        }

        var keys = new HashSet<Guid>();
        foreach (var map in context.Maps.All)
        {
            var source = ValidationSources.Map(map.Definition.Id);
            var events = map.Definition.Events;
            if (events.Length > EventPlacement.MaxPerMap)
            {
                context.Error(
                    ValidationCodes.InvalidEvent,
                    FormattableString.Invariant($"A map holds at most {EventPlacement.MaxPerMap} events."),
                    source);
            }

            foreach (var placement in events)
            {
                if (!keys.Add(placement.Key))
                {
                    context.Error(
                        ValidationCodes.InvalidEvent,
                        FormattableString.Invariant(
                            $"Two events share the key '{placement.Key:D}'. Give each copy its own, or they share memory."),
                        source);
                }

                if (!context.Definitions.Events.TryGet(placement.Event, out _))
                {
                    context.Error(
                        ValidationCodes.InvalidEvent,
                        FormattableString.Invariant(
                            $"The map places the event '{placement.Event.Value:D}', which does not exist."),
                        source);
                }

                if (!map.Definition.Contains(placement.Position))
                {
                    context.Error(
                        ValidationCodes.InvalidEvent,
                        FormattableString.Invariant(
                            $"An event at {placement.Position.X},{placement.Position.Y} is outside the map."),
                        source);
                }
            }
        }
    }

    private static void Commands(
        ValidationContext context,
        ImmutableArray<EventCommand> commands,
        string source,
        string field,
        int depth,
        ref int count)
    {
        if (depth > EventDefinition.MaxDepth)
        {
            context.Error(
                ValidationCodes.InvalidEvent,
                FormattableString.Invariant($"Commands nest more than {EventDefinition.MaxDepth} deep at '{field}'."),
                source);
            return;
        }

        for (var index = 0; index < commands.Length; index++)
        {
            count++;
            var path = FormattableString.Invariant($"{field}[{index}]");
            void Fail(string problem) => context.Error(
                ValidationCodes.InvalidEvent, $"The command at '{path}' {problem}", source);

            switch (commands[index])
            {
                case EffectsCommand effects:
                    if (effects.Effects.Length is 0 or > EffectLimits.MaxEffectsPerItem)
                    {
                        Fail(FormattableString.Invariant($"needs 1 to {EffectLimits.MaxEffectsPerItem} effects."));
                    }

                    for (var effect = 0; effect < effects.Effects.Length; effect++)
                    {
                        EffectRules.ValidateEffect(
                            context,
                            effects.Effects[effect],
                            source,
                            FormattableString.Invariant($"{path}.effects[{effect}]"));
                        if (effects.Effects[effect].DelayTicks != 0 || effects.Effects[effect].RepeatCount != 0)
                        {
                            Fail("delays or repeats an effect; use a wait command instead.");
                        }
                    }

                    break;
                case ChoicesCommand question:
                    if (question.Choices.Length is 0 or > EventDefinition.MaxChoices)
                    {
                        Fail(FormattableString.Invariant($"needs 1 to {EventDefinition.MaxChoices} choices."));
                    }

                    for (var choice = 0; choice < question.Choices.Length; choice++)
                    {
                        var at = FormattableString.Invariant($"{path}.choices[{choice}]");
                        ConditionRules.Validate(context, question.Choices[choice].Conditions, source, at + ".conditions");
                        Commands(context, question.Choices[choice].Commands, source, at + ".commands", depth + 1, ref count);
                    }

                    break;
                case IfCommand branch:
                    ConditionRules.Validate(context, branch.Conditions, source, path + ".conditions");
                    Commands(context, branch.Then, source, path + ".then", depth + 1, ref count);
                    Commands(context, branch.Else, source, path + ".else", depth + 1, ref count);
                    break;
                case WaitCommand wait when wait.Ticks is < 1 or > 18000:
                    Fail("waits for 1 to 18000 ticks.");
                    break;
            }
        }
    }
}
