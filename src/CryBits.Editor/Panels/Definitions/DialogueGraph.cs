using System.Collections.Immutable;
using Avalonia;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Editor.Panels.Graph;
using CryBits.Editor.Panels.Shell;
using Nox.Avalonia.Graph;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>Which lines of a dialogue a conversation can ever say.</summary>
public static class DialogueReach
{
    /// <summary>
    /// The lines a conversation can start at: it takes the first whose conditions hold, so none after a
    /// line without conditions.
    /// </summary>
    public static IEnumerable<DialogueNodeRow> Starts(IReadOnlyList<DialogueNodeRow> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            if (!HasStartCondition(node))
            {
                yield break;
            }
        }
    }

    /// <summary>Whether the line is said only when something holds.</summary>
    public static bool HasStartCondition(DialogueNodeRow node) =>
        !node.ConditionQuest.IsNone || node.ConditionMinLevel > 0 || node.Conditions.Rows.Count > 0;

    /// <summary>The lines no start and no chain of choices leads to.</summary>
    public static IReadOnlySet<DialogueNodeRow> Unreachable(IReadOnlyList<DialogueNodeRow> nodes)
    {
        var byKey = new Dictionary<string, DialogueNodeRow>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            byKey.TryAdd(node.Key, node);
        }

        var rest = new HashSet<DialogueNodeRow>(nodes);
        var open = new Stack<DialogueNodeRow>(Starts(nodes));
        while (open.TryPop(out var node))
        {
            if (!rest.Remove(node))
            {
                continue;
            }

            foreach (var choice in node.Choices)
            {
                if (choice.Next.Id is { } key && byKey.TryGetValue(key, out var next))
                {
                    open.Push(next);
                }
            }
        }

        return rest;
    }
}

/// <summary>
/// The dialogue of the form as a graph: lines are nodes and choices are links. It holds no content of its
/// own, so every change is the same edit the list makes.
/// </summary>
public sealed class DialogueGraph : ViewModelBase
{
    private readonly DialogueEditorForm _form;
    private readonly Func<string?> _project;
    private readonly Dictionary<Guid, Dictionary<string, Point>> _places = [];
    private readonly Dictionary<DialogueNodeRow, string> _ids = [];
    private Dictionary<string, DialogueNodeRow> _rows = [with(StringComparer.Ordinal)];
    private IReadOnlyList<GraphNode> _nodes = [];
    private DialogueNodeRow? _selected;
    private Point? _nextPlace;

    internal DialogueGraph(DialogueEditorForm form, Func<string?> project)
    {
        _form = form;
        _project = project;
        form.DiagnosticsChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when the dialogue changed and the graph should be built again.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the graph is shown instead of the list.</summary>
    public bool IsShown
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsListShown));
                OnPropertyChanged(nameof(ListNodes));
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>The lines the list draws; none while the graph is shown, so it is not built twice.</summary>
    public IReadOnlyList<DialogueNodeRow>? ListNodes => IsShown ? null : _form.Nodes;

    /// <summary>Whether the list is shown.</summary>
    public bool IsListShown
    {
        get => !IsShown;
        set => IsShown = !value;
    }

    /// <summary>The identity of the dialogue the last build drew.</summary>
    public Guid Dialogue { get; private set; }

    /// <summary>The line whose full form is beside the graph.</summary>
    public DialogueNodeRow? Selected
    {
        get => _selected;
        private set
        {
            if (SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    /// <summary>Whether a line is selected.</summary>
    public bool HasSelection => _selected is not null;

    /// <summary>The node id of the selected line.</summary>
    public string? SelectedId { get; private set; }

    /// <summary>How many lines there are, and how many are never reached.</summary>
    public string Summary
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Where each node stands.</summary>
    public IReadOnlyDictionary<string, Point> Places => _places.TryGetValue(Dialogue, out var places) ? places : [];

    /// <summary>Drops what was read from the open game, when it is closed or read again.</summary>
    public void Forget()
    {
        _places.Clear();
        _ids.Clear();
        Dialogue = Guid.Empty;
        SelectedId = null;
        Selected = null;
    }

    /// <summary>Reads the form and returns its nodes, placing the ones that have no place yet.</summary>
    public IReadOnlyList<GraphNode> Build()
    {
        if (Dialogue != _form.Id)
        {
            Dialogue = _form.Id;
            SelectedId = null;
            _ids.Clear();
        }

        var rows = _form.Nodes;
        var unreachable = DialogueReach.Unreachable(rows);
        var starts = DialogueReach.Starts(rows).ToArray();

        // Keys are unique in a valid dialogue; a half-typed one must not break the drawing.
        _rows = [with(StringComparer.Ordinal)];
        var idOfKey = new Dictionary<string, string>(StringComparer.Ordinal);
        var ids = new List<string>(rows.Count);
        foreach (var row in rows)
        {
            var id = row.Key.Length == 0 ? "(no key)" : row.Key;
            for (var number = 2; _rows.ContainsKey(id); number++)
            {
                id = FormattableString.Invariant($"{row.Key} ({number})");
            }

            _rows.Add(id, row);
            idOfKey.TryAdd(row.Key, id);
            ids.Add(id);
        }

        var nodes = new List<GraphNode>(rows.Count);
        foreach (var row in rows)
        {
            var id = ids[nodes.Count];
            var title = id;
            if (starts.Contains(row))
            {
                title += DialogueReach.HasStartCondition(row) ? "  · starts if…" : "  · starts here";
            }

            if (unreachable.Contains(row))
            {
                title += "  · ! never reached";
            }

            var ports = row
                .Choices.Select(
                    (choice, index) =>
                    {
                        var text = choice.Text.Length == 0 ? "(no words yet)" : choice.Text;
                        var next = choice.Next.Id;
                        var target = next is null ? null : idOfKey.GetValueOrDefault(next);
                        var end =
                            next is null ? " [ends]"
                            : target is null ? FormattableString.Invariant($" [missing: {next}]")
                            : string.Empty;
                        return new GraphPort(FormattableString.Invariant($"{index + 1}.{end} {text}"), target);
                    }
                )
                .ToImmutableArray();

            nodes.Add(
                new GraphNode(
                    id,
                    title,
                    row.Text.Length == 0 ? "(nothing said yet)" : row.Text,
                    ports,
                    Marked: unreachable.Contains(row),
                    CanAddPort: row.Choices.Count < DialogueDefinition.MaxChoices
                )
            );
        }

        _nodes = nodes;
        Place(rows, ids);
        SelectedId = _selected is not null && _ids.TryGetValue(_selected, out var kept) ? kept : SelectedId;
        Selected = SelectedId is not null ? _rows.GetValueOrDefault(SelectedId) : null;
        SelectedId = Selected is null ? null : SelectedId;
        foreach (var gone in _ids.Keys.Where(row => !rows.Contains(row)).ToArray())
        {
            _ids.Remove(gone);
        }

        Summary =
            unreachable.Count == 0
                ? FormattableString.Invariant($"{rows.Count} lines")
                : FormattableString.Invariant($"{rows.Count} lines, ! {unreachable.Count} never reached");
        return nodes;
    }

    /// <summary>Selects a node, or none.</summary>
    public void Select(string? id)
    {
        SelectedId = id is not null && _rows.ContainsKey(id) ? id : null;
        Selected = SelectedId is null ? null : _rows[SelectedId];
    }

    /// <summary>Makes a choice lead to a line, or end the conversation.</summary>
    public void Connect(string node, int choice, string? target)
    {
        if (ChoiceAt(node, choice) is not { } row)
        {
            return;
        }

        string? key = null;
        if (target is not null)
        {
            if (!_rows.TryGetValue(target, out var line) || line.Key.Length == 0)
            {
                return;
            }

            key = line.Key;
        }

        row.Next = DialogueEditorForm.NextChoiceFor(key);
        _form.Commit();
    }

    /// <summary>Adds a line at a place and makes a choice lead to it, as one edit.</summary>
    public void AddLineFrom(string node, int choice, Point at)
    {
        if (ChoiceAt(node, choice) is { } row)
        {
            _nextPlace = at;
            _form.AddNode(row);
        }
    }

    /// <summary>Adds a line that nothing leads to yet, and selects it.</summary>
    public void AddLine(Point? at = null)
    {
        _nextPlace = at;
        _form.AddNode(null);
        if (_form.Nodes.Count > 0)
        {
            SelectedId = _form.Nodes[^1].Key;
            _selected = _form.Nodes[^1];
            Build();
            OnPropertyChanged(nameof(Selected));
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    /// <summary>Adds a choice to a line.</summary>
    public void AddChoice(string node)
    {
        if (_rows.TryGetValue(node, out var row))
        {
            _form.AddChoice(row);
            Build();
            Select(_ids.GetValueOrDefault(row));
        }
    }

    /// <summary>Keeps where the maker left a node.</summary>
    public void Move(string node, Point to)
    {
        if (_places.TryGetValue(Dialogue, out var places) && places.ContainsKey(node))
        {
            places[node] = to;
            Persist();
        }
    }

    /// <summary>Arranges every node again, forgetting where they were put.</summary>
    public void Tidy()
    {
        var starts = DialogueReach.Starts(_form.Nodes).Select(row => _ids.GetValueOrDefault(row)).OfType<string>();
        _places[Dialogue] = GraphLayout.Arrange(_nodes, starts);
        Persist();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private DialogueChoiceRow? ChoiceAt(string node, int choice) =>
        _rows.TryGetValue(node, out var row) && (uint)choice < (uint)row.Choices.Count ? row.Choices[choice] : null;

    private void Place(IReadOnlyList<DialogueNodeRow> rows, List<string> ids)
    {
        if (!_places.TryGetValue(Dialogue, out var places))
        {
            _places[Dialogue] = places = GraphLayoutStore.Load(_project(), Dialogue);
        }

        // A renamed line stays where it was.
        for (var index = 0; index < rows.Count; index++)
        {
            if (
                _ids.TryGetValue(rows[index], out var before)
                && before != ids[index]
                && !places.ContainsKey(ids[index])
                && places.TryGetValue(before, out var at)
            )
            {
                places[ids[index]] = at;
            }

            _ids[rows[index]] = ids[index];
        }

        var unplaced = ids.Where(id => !places.ContainsKey(id)).ToArray();
        if (unplaced.Length == 0)
        {
            return;
        }

        var starts = DialogueReach.Starts(rows).Select(row => _ids[row]);
        var arranged = GraphLayout.Arrange(_nodes, starts);
        if (unplaced.Length == ids.Count)
        {
            foreach (var (id, at) in arranged)
            {
                places[id] = at;
            }
        }
        else
        {
            // What is already there does not move: a new line goes where it was dropped, or underneath.
            foreach (var id in unplaced)
            {
                var below = _nodes
                    .Where(node => places.ContainsKey(node.Id))
                    .Select(node =>
                        places[node.Id].Y + GraphMetrics.Default.HeightOf(node) + GraphMetrics.Default.RowGap
                    )
                    .DefaultIfEmpty(0)
                    .Max();
                places[id] = _nextPlace ?? new Point(0, below);
                _nextPlace = null;
            }
        }

        _nextPlace = null;
    }

    private void Persist()
    {
        var places = _places[Dialogue];
        GraphLayoutStore.Save(
            _project(),
            Dialogue,
            _nodes.Where(node => places.ContainsKey(node.Id)).ToDictionary(node => node.Id, node => places[node.Id])
        );
    }
}
