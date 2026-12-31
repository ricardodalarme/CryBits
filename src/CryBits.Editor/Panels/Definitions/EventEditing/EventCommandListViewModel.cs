using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Ui.Controls;
using Nox.Avalonia.Graph;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The page's commands, as a list or a graph, and the buttons that add and move them.</summary>
public sealed class EventCommandListViewModel : EventPartViewModel
{
    private readonly EventCommandKinds _kinds = new();
    private readonly EventLineDescriber _describer;
    private readonly EventGraphBuilder _graph;

    internal EventCommandListViewModel(EventDocument document)
        : base(document)
    {
        _describer = new EventLineDescriber(document);
        _graph = new EventGraphBuilder(document, _describer);
        AddLineCommand = new RelayCommand(AddLine);
        RemoveLineCommand = new RelayCommand(RemoveLine);
        MoveLineUpCommand = new RelayCommand(() => MoveLine(-1));
        MoveLineDownCommand = new RelayCommand(() => MoveLine(1));
        AddChoiceCommand = new RelayCommand(AddChoice);
        BuildAddCommandMenu();
        document.LineSelected += (_, _) =>
        {
            OnPropertyChanged(nameof(LineIndex));
            OnPropertyChanged(nameof(CanAddChoice));
        };
    }

    /// <summary>The page's commands as indented sentences.</summary>
    public ObservableCollection<EventLineRow> Lines { get; } = [];

    /// <summary>The commands of the page as a graph.</summary>
    public IReadOnlyList<GraphNode> Graph()
    {
        var trigger = (int)(Page?.Trigger ?? EventTrigger.Talk);
        return _graph.Build(EventPageSettingsViewModel.TriggerName(trigger));
    }

    public void RefreshKinds()
    {
        _kinds.Read(Document.Vocabulary);
        if (NewKindIndex >= CommandKinds.Count)
        {
            NewKindIndex = 0;
        }

        BuildAddCommandMenu();
        OnPropertyChanged(nameof(CommandKinds));
    }

    /// <summary>Adds a command after the selected line, or into the selected block.</summary>
    public RelayCommand AddLineCommand { get; }

    /// <summary>Removes the selected command or answer.</summary>
    public RelayCommand RemoveLineCommand { get; }

    /// <summary>Moves the selected command up in its block.</summary>
    public RelayCommand MoveLineUpCommand { get; }

    /// <summary>Moves the selected command down in its block.</summary>
    public RelayCommand MoveLineDownCommand { get; }

    /// <summary>Adds an answer to the selected question.</summary>
    public RelayCommand AddChoiceCommand { get; }

    /// <summary>The selected line.</summary>
    public int LineIndex
    {
        get => Document.LineIndex;
        set
        {
            if (!Document.Loading && value != Document.LineIndex && value >= -1 && value < Document.Lines.Length)
            {
                Document.SelectLine(value);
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

    /// <summary>Whether another answer can be added.</summary>
    public bool CanAddChoice =>
        Line?.Command is ChoicesCommand question && question.Choices.Length < EventDefinition.MaxChoices;

    /// <summary>The commands that can be added.</summary>
    public IReadOnlyList<string> CommandKinds => _kinds.Names;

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

    /// <summary>The kinds of command that can be added, grouped.</summary>
    internal AddMenuViewModel? AddCommandMenu
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private void BuildAddCommandMenu() =>
        AddCommandMenu = new AddMenuViewModel(
            "+ Command",
            "Add command",
            CommandKinds.Select(
                (kind, index) =>
                    (
                        EventCommandKinds.GroupOf(kind),
                        kind,
                        (Action)(
                            () =>
                            {
                                NewKindIndex = index;
                                AddLineCommand.Execute(null);
                            }
                        )
                    )
            )
        );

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
                Document.Commands(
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
        Document.Commands(commands, line.Block, Math.Min(line.Index, left - 1), []);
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
        Document.Commands(commands, line.Block, target, []);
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
        Document.Commands(commands, outer.Add(new EventBlockStep(at, more.Choices.Length - 1)), -1, edits);
    }

    private void AddLine()
    {
        if (Page is not { } page)
        {
            return;
        }

        var edits = new List<WorkspaceEdit>();
        var command = _kinds.Create(CommandKinds[NewKindIndex], Catalogs, (text, suffix) =>
            Write(default, text, suffix, edits)
        );
        if (command is null)
        {
            return;
        }

        var (block, index) = Line switch
        {
            null => (ImmutableArray<EventBlockStep>.Empty, EventCommandTree.Block(page.Commands, []).Length),
            { IsHeader: true } header => (header.Block, EventCommandTree.Block(page.Commands, header.Block).Length),
            var line => (line.Block, line.Index + 1),
        };
        Document.Commands(
            EventCommandTree.Change(page.Commands, block, list => list.Insert(index, command)),
            block,
            index,
            edits
        );
    }

    // Rows are changed in place: replacing the list on leaving a text box would swallow the click that left it.
    private void ShowLines()
    {
        while (Lines.Count > Document.Lines.Length)
        {
            Lines.RemoveAt(Lines.Count - 1);
        }

        for (var index = 0; index < Document.Lines.Length; index++)
        {
            if (index == Lines.Count)
            {
                Lines.Add(new EventLineRow());
            }

            Lines[index].Text = _describer.Describe(Document.Lines[index]);
        }
    }

    protected override void OnShown()
    {
        ShowLines();
        base.OnShown();
    }
}
