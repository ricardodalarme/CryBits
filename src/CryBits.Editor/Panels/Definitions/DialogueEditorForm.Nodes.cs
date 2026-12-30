using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class DialogueEditorForm : ViewModelBase
{
    /// <summary>Adds a node. The new node is committed immediately.</summary>
    public RelayCommand AddNodeCommand { get; }

    internal ReferenceChoice QuestChoiceFor(ContentId<QuestDefinition>? quest)
    {
        if (quest is not { } id)
        {
            return ReferenceChoice.None;
        }

        var key = id.Value.ToString("D");
        return QuestChoices.FirstOrDefault(choice => string.Equals(choice.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? ReferenceChoice.None;
    }

    internal static ReferenceChoice NextChoiceFor(string? next) =>
        string.IsNullOrEmpty(next) ? new ReferenceChoice(null, "End conversation") : new ReferenceChoice(next, next);

    internal void RefreshNextChoices()
    {
        var keys = _nodes
            .Select(static node => node.Key?.Trim() ?? string.Empty)
            .Where(static key => key.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var choices = new List<ReferenceChoice> { new(null, "End conversation") };
        choices.AddRange(keys.Select(static key => new ReferenceChoice(key, key)));
        var known = choices.Select(static choice => choice.Id ?? string.Empty).ToHashSet(StringComparer.Ordinal);
        foreach (var node in _nodes)
        {
            var missing = node
                .Choices.Select(static choice => choice.Next.Id)
                .Where(id => !string.IsNullOrEmpty(id) && !known.Contains(id!))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach (var key in missing)
            {
                choices.Add(new ReferenceChoice(key, FormattableString.Invariant($"Missing node '{key}'")));
                known.Add(key!);
            }
        }

        var options = choices.AsReadOnly();
        foreach (var node in _nodes)
        {
            node.SetNextOptions(options);
            foreach (var choice in node.Choices)
            {
                choice.SetNextOptions(options);
                if (choice.Next is { IsNone: false } current)
                {
                    var match = options.FirstOrDefault(option =>
                        string.Equals(option.Id, current.Id, StringComparison.Ordinal)
                    );
                    if (match is not null && !ReferenceEquals(match, choice.Next) && match != choice.Next)
                    {
                        choice.Next = match;
                    }
                }
            }
        }
    }

    private DialogueNodeRow CreateNodeRow(DialogueNode node)
    {
        var row = new DialogueNodeRow(this)
        {
            Key = node.Key,
            TextKey = node.Text,
            Text = GameText.Read(_localization, node.Text),
            ConditionQuest = QuestChoiceFor(node.When.Quest),
            ConditionState = node.When.Is,
            ConditionMinLevel = node.When.MinLevel,
            Conditions = ConditionValue(node.Conditions),
        };
        foreach (var choice in node.Choices)
        {
            row.Choices.Add(
                new DialogueChoiceRow(this, row)
                {
                    TextKey = choice.Text,
                    Text = GameText.Read(_localization, choice.Text),
                    LockedKey = choice.LockedText,
                    LockedText = GameText.Read(_localization, choice.LockedText),
                    ConditionQuest = QuestChoiceFor(choice.When.Quest),
                    ConditionState = choice.When.Is,
                    ConditionMinLevel = choice.When.MinLevel,
                    Conditions = ConditionValue(choice.Conditions),
                    Effects = EffectValue(choice.Effects),
                    Next = NextChoiceFor(choice.Next),
                    OpensShop = choice.OpensShop,
                    StartsQuest = QuestChoiceFor(choice.StartsQuest),
                    FinishesQuest = QuestChoiceFor(choice.FinishesQuest),
                }
            );
        }

        return row;
    }

    private void AddNode() => AddNode(null);

    /// <summary>Adds a node, and makes <paramref name="from"/> lead to it in the same edit.</summary>
    internal void AddNode(DialogueChoiceRow? from)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var keys = _nodes.Select(static node => node.Key).ToHashSet(StringComparer.Ordinal);
        var name = "node";
        var number = _nodes.Count + 1;
        while (keys.Contains(FormattableString.Invariant($"{name}_{number}")))
        {
            number++;
        }

        var row = new DialogueNodeRow(this)
        {
            Key = FormattableString.Invariant($"{name}_{number}"),
            ConditionQuest = ReferenceChoice.None,
        };
        _nodes.Add(row);
        // The options come first: a picker shown for the choice drops a target it does not list yet.
        RefreshNextChoices();
        from?.Next = NextChoiceFor(row.Key);

        Commit();
    }

    internal void AddChoice(DialogueNodeRow node)
    {
        if (_loading)
        {
            return;
        }

        var row = new DialogueChoiceRow(this, node)
        {
            ConditionQuest = ReferenceChoice.None,
            Next = new ReferenceChoice(null, "End conversation"),
            StartsQuest = ReferenceChoice.None,
            FinishesQuest = ReferenceChoice.None,
        };
        node.Choices.Add(row);
        RefreshNextChoices();
        Commit();
    }

    internal void RemoveNode(DialogueNodeRow node)
    {
        if (_loading)
        {
            return;
        }

        _nodes.Remove(node);
        RefreshNextChoices();
        Commit();
    }

    internal void RemoveChoice(DialogueNodeRow node, DialogueChoiceRow choice)
    {
        if (_loading)
        {
            return;
        }

        node.Choices.Remove(choice);
        RefreshNextChoices();
        Commit();
    }
}
