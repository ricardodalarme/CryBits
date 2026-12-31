using System.Collections.ObjectModel;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>Adds and removes the nodes and choices of the dialogue being edited.</summary>
internal sealed class DialogueNodeEdits(DialogueEditorForm form, ObservableCollection<DialogueNodeRow> nodes)
{
    /// <summary>Adds a node, and makes <paramref name="from"/> lead to it in the same edit.</summary>
    public void AddNode(DialogueChoiceRow? from)
    {
        if (!form.AcceptsEdits || !form.HasDraft)
        {
            return;
        }

        var keys = nodes.Select(static node => node.Key).ToHashSet(StringComparer.Ordinal);
        var name = "node";
        var number = nodes.Count + 1;
        while (keys.Contains(FormattableString.Invariant($"{name}_{number}")))
        {
            number++;
        }

        var row = new DialogueNodeRow(form)
        {
            Key = FormattableString.Invariant($"{name}_{number}"),
            ConditionQuest = ReferenceChoice.None,
        };
        nodes.Add(row);
        // The options come first: a picker shown for the choice drops a target it does not list yet.
        DialogueNextChoices.Refresh(nodes);
        from?.Next = DialogueNextChoices.For(row.Key);

        form.Commit();
    }

    public void AddChoice(DialogueNodeRow node)
    {
        if (!form.AcceptsEdits)
        {
            return;
        }

        var row = new DialogueChoiceRow(form, node)
        {
            ConditionQuest = ReferenceChoice.None,
            Next = new ReferenceChoice(null, "End conversation"),
            StartsQuest = ReferenceChoice.None,
            FinishesQuest = ReferenceChoice.None,
        };
        node.Choices.Add(row);
        DialogueNextChoices.Refresh(nodes);
        form.Commit();
    }

    public void RemoveNode(DialogueNodeRow node)
    {
        if (!form.AcceptsEdits)
        {
            return;
        }

        nodes.Remove(node);
        DialogueNextChoices.Refresh(nodes);
        form.Commit();
    }

    public void RemoveChoice(DialogueNodeRow node, DialogueChoiceRow choice)
    {
        if (!form.AcceptsEdits)
        {
            return;
        }

        node.Choices.Remove(choice);
        DialogueNextChoices.Refresh(nodes);
        form.Commit();
    }
}
