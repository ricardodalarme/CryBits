using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Editor.Panels.Graph;

namespace CryBits.Editor.Panels.Definitions;

// The commands of the page as a graph, for looking at; a node selects its line of the list.
public sealed partial class EventEditorForm
{
    /// <summary>The node the graph starts at.</summary>
    public const string GraphStart = "start";

    /// <summary>Whether the commands are shown as a graph instead of a list.</summary>
    public bool IsGraphShown
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsListShown));
            }
        }
    }

    /// <summary>Whether the commands are shown as a list.</summary>
    public bool IsListShown
    {
        get => !IsGraphShown;
        set => IsGraphShown = !value;
    }

    /// <summary>
    /// The commands of the page and the ways through them. A command's node is named by its line in the
    /// list.
    /// </summary>
    public IReadOnlyList<GraphNode> Graph()
    {
        var nodes = new List<GraphNode>();
        if (Page is not { } page)
        {
            return nodes;
        }

        var line = 0;
        var first = Wire(Number(page.Commands, ref line), after: null, afterLoop: null, nodes);
        nodes.Insert(
            0,
            new GraphNode(
                GraphStart,
                "The page starts",
                (uint)TriggerIndex < (uint)Triggers.Count ? Triggers[TriggerIndex] : string.Empty,
                [Way("first", first)]
            )
        );
        return nodes;
    }

    private sealed record Step(int Line, EventCommand Command, ImmutableArray<List<Step>> Blocks);

    // Numbers the commands as the list shows them: a command, then each block behind its heading.
    private static List<Step> Number(ImmutableArray<EventCommand> commands, ref int line)
    {
        var steps = new List<Step>();
        foreach (var command in commands.IsDefault ? [] : commands)
        {
            var at = line++;
            var blocks = ImmutableArray.CreateBuilder<List<Step>>();
            foreach (var block in EventCommandTree.Blocks(command))
            {
                line++;
                blocks.Add(Number(block, ref line));
            }

            steps.Add(new Step(at, command, blocks.ToImmutable()));
        }

        return steps;
    }

    // Adds the nodes of a block and returns where it is entered: its first command, or what follows it.
    private string? Wire(List<Step> block, string? after, string? afterLoop, List<GraphNode> nodes)
    {
        var next = after;
        for (var index = block.Count - 1; index >= 0; index--)
        {
            var step = block[index];
            var id = FormattableString.Invariant($"{step.Line}");
            var ports = new List<GraphPort>();
            switch (step.Command)
            {
                case IfCommand:
                    ports.Add(Way("then", Wire(step.Blocks[0], next, afterLoop, nodes)));
                    ports.Add(Way("else", Wire(step.Blocks[1], next, afterLoop, nodes)));
                    break;
                case ChoicesCommand question:
                    for (var answer = 0; answer < step.Blocks.Length; answer++)
                    {
                        ports.Add(
                            Way(
                                $"\"{Read(question.Choices[answer].Text)}\"",
                                Wire(step.Blocks[answer], next, afterLoop, nodes)
                            )
                        );
                    }

                    break;
                case RepeatCommand:
                    ports.Add(Way("each time", Wire(step.Blocks[0], id, next, nodes)));
                    ports.Add(Way("afterwards", next));
                    break;
                case BreakCommand:
                    ports.Add(Way("stop repeating", afterLoop));
                    break;
                case EndCommand:
                    break;
                default:
                    ports.Add(Way("next", next));
                    break;
            }

            var kind = step.Command switch
            {
                SayCommand => "Say",
                ChoicesCommand => "Ask",
                IfCommand => "If",
                RepeatCommand => "Repeat",
                EndCommand => "End",
                EffectsCommand => "Effects",
                _ => "Command",
            };
            nodes.Insert(0, new GraphNode(id, kind, Describe(new EventLine([], 0, 0, step.Command)), [.. ports]));
            next = id;
        }

        return next;
    }

    private static GraphPort Way(string label, string? target) =>
        new(target is null ? $"{label} [ends]" : label, target);
}
