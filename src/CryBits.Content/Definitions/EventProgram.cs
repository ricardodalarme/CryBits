using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>One step of a compiled page.</summary>
/// <param name="Command">The command, or <see langword="null"/> for a plain jump.</param>
/// <param name="Jump">
/// For a jump, where to go. For an <see cref="IfCommand"/>, where to go when its conditions fail.
/// </param>
/// <param name="Targets">For a <see cref="ChoicesCommand"/>, where each answer starts.</param>
public readonly record struct EventStep(EventCommand? Command, int Jump, ImmutableArray<int> Targets);

/// <summary>
/// A page's commands laid out flat, so a running event is only a number. The server runs it and the
/// player's program reads the text of the step it is told about.
/// </summary>
public static class EventProgram
{
    /// <summary>Lays out a page's commands. A position at the length of the result means the end.</summary>
    public static ImmutableArray<EventStep> Compile(ImmutableArray<EventCommand> commands)
    {
        var steps = new List<EventStep>();
        Emit(steps, commands);
        return [.. steps];
    }

    private static void Emit(List<EventStep> steps, ImmutableArray<EventCommand> commands)
    {
        if (commands.IsDefaultOrEmpty)
        {
            return;
        }

        foreach (var command in commands)
        {
            var at = steps.Count;
            steps.Add(new EventStep(command, 0, []));
            switch (command)
            {
                case IfCommand branch:
                    Emit(steps, branch.Then);
                    var skip = steps.Count;
                    steps.Add(default);
                    var otherwise = steps.Count;
                    Emit(steps, branch.Else);
                    steps[skip] = new EventStep(null, steps.Count, []);
                    steps[at] = new EventStep(command, otherwise, []);
                    break;
                case ChoicesCommand question:
                    var targets = ImmutableArray.CreateBuilder<int>();
                    var exits = new List<int>();
                    foreach (var choice in question.Choices)
                    {
                        targets.Add(steps.Count);
                        Emit(steps, choice.Commands);
                        exits.Add(steps.Count);
                        steps.Add(default);
                    }

                    foreach (var exit in exits)
                    {
                        steps[exit] = new EventStep(null, steps.Count, []);
                    }

                    steps[at] = new EventStep(command, 0, targets.ToImmutable());
                    break;
            }
        }
    }
}
