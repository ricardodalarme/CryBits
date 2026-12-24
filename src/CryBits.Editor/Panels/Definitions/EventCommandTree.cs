using System.Collections.Immutable;
using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>One step into a command that holds commands: which command, and which of its blocks.</summary>
/// <param name="Index">The command in the block above.</param>
/// <param name="Branch">Then or else of an if, the answer of a question, or the body of a repeat.</param>
public readonly record struct EventBlockStep(int Index, int Branch);

/// <summary>A line of a page shown as a flat, indented list.</summary>
/// <param name="Block">The way to a block.</param>
/// <param name="Index">The command in that block, or -1 for the line that opens the block.</param>
/// <param name="Depth">How far it is indented.</param>
/// <param name="Command">The command, or the one that owns the opened block.</param>
public sealed record EventLine(ImmutableArray<EventBlockStep> Block, int Index, int Depth, EventCommand Command)
{
    /// <summary>Whether the line opens a block: then, else or an answer.</summary>
    public bool IsHeader => Index < 0;

    /// <summary>Whether two lines stand at the same place.</summary>
    public bool SamePlace(EventLine? other) =>
        other is not null && Index == other.Index && Block.SequenceEqual(other.Block);
}

/// <summary>Reads and changes the commands of a page without touching the originals.</summary>
public static class EventCommandTree
{
    /// <summary>The page as lines, blocks indented under the command that owns them.</summary>
    public static ImmutableArray<EventLine> Lines(ImmutableArray<EventCommand> commands)
    {
        var lines = ImmutableArray.CreateBuilder<EventLine>();
        Add(lines, commands, [], 0);
        return lines.ToImmutable();
    }

    /// <summary>The commands of a block.</summary>
    public static ImmutableArray<EventCommand> Block(
        ImmutableArray<EventCommand> commands, ImmutableArray<EventBlockStep> path)
    {
        foreach (var step in path)
        {
            commands = Blocks(commands[step.Index])[step.Branch];
        }

        return commands.IsDefault ? [] : commands;
    }

    /// <summary>The page with one block replaced.</summary>
    public static ImmutableArray<EventCommand> Change(
        ImmutableArray<EventCommand> commands,
        ImmutableArray<EventBlockStep> path,
        Func<ImmutableArray<EventCommand>, ImmutableArray<EventCommand>> change)
    {
        if (path.IsEmpty)
        {
            return change(commands.IsDefault ? [] : commands);
        }

        var step = path[0];
        var command = commands[step.Index];
        var inner = Change(Blocks(command)[step.Branch], path.RemoveAt(0), change);
        return commands.SetItem(step.Index, WithBlock(command, step.Branch, inner));
    }

    /// <summary>The blocks a command holds; none for most commands.</summary>
    public static ImmutableArray<ImmutableArray<EventCommand>> Blocks(EventCommand command) => command switch
    {
        IfCommand branch => [branch.Then, branch.Else],
        ChoicesCommand question => [.. question.Choices.Select(static choice => choice.Commands)],
        RepeatCommand loop => [loop.Commands],
        _ => [],
    };

    private static EventCommand WithBlock(EventCommand command, int branch, ImmutableArray<EventCommand> block) =>
        command switch
        {
            IfCommand test => branch == 0 ? test with { Then = block } : test with { Else = block },
            ChoicesCommand question => question with
            {
                Choices = question.Choices.SetItem(branch, question.Choices[branch] with { Commands = block }),
            },
            RepeatCommand loop => loop with { Commands = block },
            _ => command,
        };

    private static void Add(
        ImmutableArray<EventLine>.Builder lines,
        ImmutableArray<EventCommand> commands,
        ImmutableArray<EventBlockStep> path,
        int depth)
    {
        for (var index = 0; !commands.IsDefault && index < commands.Length; index++)
        {
            var command = commands[index];
            lines.Add(new EventLine(path, index, depth, command));
            var blocks = Blocks(command);
            for (var branch = 0; branch < blocks.Length; branch++)
            {
                var inner = path.Add(new EventBlockStep(index, branch));

                // A repeat has one block, which needs no line of its own.
                if (command is not RepeatCommand)
                {
                    lines.Add(new EventLine(inner, -1, depth + 1, command));
                }

                Add(lines, blocks[branch], inner, depth + (command is RepeatCommand ? 1 : 2));
            }
        }
    }
}
