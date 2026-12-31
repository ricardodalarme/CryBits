using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    /// <summary>Selects the page and the command line a validation path leads through.</summary>
    internal void Reveal(ValidationPath path)
    {
        if (path.Steps is not [{ Name: "pages", Index: { } page }, ..])
        {
            return;
        }

        PageIndex = page;
        if (Page is not { } current || PageIndex != page)
        {
            return;
        }

        var block = ImmutableArray<EventBlockStep>.Empty;
        EventLine? place = null;
        var steps = path.Steps;
        // commands[j], then into then[k], else[k] or choices[c].commands[k].
        for (var at = 1; at < steps.Length && steps[at] is { Name: "commands" or "then" or "else", Index: { } index }; )
        {
            place = new EventLine(block, index, 0, new EndCommand());
            at++;
            if (at >= steps.Length)
            {
                break;
            }

            if (steps[at] is { Name: "then" or "else" } side)
            {
                block = block.Add(new EventBlockStep(index, side.Name == "then" ? 0 : 1));
            }
            else if (steps[at] is { Name: "choices", Index: { } choice })
            {
                block = block.Add(new EventBlockStep(index, choice));
                place = new EventLine(block, -1, 0, new EndCommand());
                at++;
                if (at >= steps.Length || steps[at].Name != "commands")
                {
                    break;
                }
            }
        }

        if (place is null)
        {
            return;
        }

        var lines = EventCommandTree.Lines(current.Commands);
        for (var line = 0; line < lines.Length; line++)
        {
            if (lines[line].SamePlace(place))
            {
                LineIndex = line;
            }
        }
    }
}
