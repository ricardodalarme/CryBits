using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    /// <summary>The page's commands as indented sentences.</summary>
    public ObservableCollection<EventLineRow> Lines { get; } = [];

    /// <summary>The selected line.</summary>
    public int LineIndex
    {
        get => _line;
        set
        {
            if (!_loading && value != _line && value >= -1 && value < _lines.Length)
            {
                _line = value;
                RaiseLine();
            }
        }
    }

    /// <summary>The kind the add button adds.</summary>
    public int NewKindIndex
    {
        get;
        set
        {
            if (value >= 0 && value < CommandKinds.Count)
            {
                SetProperty(ref field, value);
            }
        }
    }

    private EventLine? Line => (uint)_line < (uint)_lines.Length ? _lines[_line] : null;

    private EventChoice? Choice =>
        Line is { IsHeader: true, Command: ChoicesCommand question } line
            ? question.Choices[line.Block[^1].Branch]
            : null;

    /// <summary>Whether another answer can be added.</summary>
    public bool CanAddChoice =>
        Line?.Command is ChoicesCommand question && question.Choices.Length < EventDefinition.MaxChoices;

    // Stages a page's new commands and leaves the given place selected.
    private void Commands(
        ImmutableArray<EventCommand> commands,
        ImmutableArray<EventBlockStep> block,
        int index,
        List<WorkspaceEdit> edits
    )
    {
        if (Definition is null || Page is not { } page)
        {
            return;
        }

        var lines = EventCommandTree.Lines(commands);
        var place = new EventLine(block, index, 0, new EndCommand());
        _line = -1;
        for (var at = 0; at < lines.Length; at++)
        {
            if (lines[at].SamePlace(place))
            {
                _line = at;
            }
        }

        if (
            !Stage(
                Definition with
                {
                    Pages = Definition.Pages.SetItem(_page, page with { Commands = commands }),
                },
                edits
            )
        )
        {
            Show();
        }
    }

    private void Replace(
        ImmutableArray<EventBlockStep> block,
        int index,
        EventCommand command,
        List<WorkspaceEdit> edits
    )
    {
        if (Page is not { } page)
        {
            return;
        }

        var commands = EventCommandTree.Change(page.Commands, block, list => list.SetItem(index, command));
        var selected = Line!;
        Commands(commands, selected.Block, selected.Index, edits);
    }

    private void RemoveLine()
    {
        if (Page is not { } page || Line is not { } line)
        {
            return;
        }

        if (line.IsHeader)
        {
            // Only an answer can go; then and else belong to their if.
            if (line.Command is ChoicesCommand question && question.Choices.Length > 1)
            {
                var step = line.Block[^1];
                var fewer = question with { Choices = question.Choices.RemoveAt(step.Branch) };
                var outer = line.Block[..^1];
                Commands(
                    EventCommandTree.Change(page.Commands, outer, list => list.SetItem(step.Index, fewer)),
                    outer,
                    step.Index,
                    []
                );
            }

            return;
        }

        var commands = EventCommandTree.Change(page.Commands, line.Block, list => list.RemoveAt(line.Index));
        var left = EventCommandTree.Block(commands, line.Block).Length;
        Commands(commands, line.Block, Math.Min(line.Index, left - 1), []);
    }

    private void MoveLine(int by)
    {
        if (Page is not { } page || Line is not { IsHeader: false } line)
        {
            return;
        }

        var target = line.Index + by;
        var block = EventCommandTree.Block(page.Commands, line.Block);
        if ((uint)target >= (uint)block.Length)
        {
            return;
        }

        var commands = EventCommandTree.Change(page.Commands, line.Block, list =>
            list.SetItem(line.Index, list[target]).SetItem(target, list[line.Index])
        );
        Commands(commands, line.Block, target, []);
    }

    private void AddChoice()
    {
        if (Page is not { } page || Line is not { Command: ChoicesCommand question } line || !CanAddChoice)
        {
            return;
        }

        var (outer, at) = line.IsHeader ? (line.Block[..^1], line.Block[^1].Index) : (line.Block, line.Index);
        var edits = new List<WorkspaceEdit>();
        var more = question with
        {
            Choices = question.Choices.Add(new EventChoice(Write(default, "Maybe", "choice", edits), [], [])),
        };
        var commands = EventCommandTree.Change(page.Commands, outer, list => list.SetItem(at, more));
        Commands(commands, outer.Add(new EventBlockStep(at, more.Choices.Length - 1)), -1, edits);
    }
}
