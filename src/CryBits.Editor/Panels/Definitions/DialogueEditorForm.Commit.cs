using System.Collections.Immutable;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class DialogueEditorForm : ViewModelBase
{
    /// <summary>Stages the row edits as a definition edit plus localization edits.</summary>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Commit()
    {
        if (_loading || IsApplying || _session is null || _draft is null)
        {
            return false;
        }

        var edits = new List<WorkspaceEdit>();
        var nodes = ImmutableArray.CreateBuilder<DialogueNode>(_nodes.Count);
        foreach (var nodeRow in _nodes)
        {
            var nodeText = WriteText(nodeRow.TextKey, nodeRow.Text, "text", edits);
            var choices = ImmutableArray.CreateBuilder<DialogueChoice>(nodeRow.Choices.Count);
            foreach (var choiceRow in nodeRow.Choices)
            {
                var choiceText = WriteText(choiceRow.TextKey, choiceRow.Text, "choice", edits);
                var lockedText = WriteText(choiceRow.LockedKey, choiceRow.LockedText, "locked", edits);
                choices.Add(
                    new DialogueChoice
                    {
                        Text = choiceText,
                        LockedText = lockedText,
                        When = ConditionOf(
                            choiceRow.ConditionQuest,
                            choiceRow.ConditionState,
                            choiceRow.ConditionMinLevel
                        ),
                        Next = choiceRow.Next.IsNone ? null : choiceRow.Next.Id,
                        OpensShop = choiceRow.OpensShop,
                        StartsQuest = QuestOf(choiceRow.StartsQuest),
                        FinishesQuest = QuestOf(choiceRow.FinishesQuest),
                        Conditions = ConditionsOf(choiceRow.Conditions),
                        Effects = EffectsOf(choiceRow.Effects),
                    }
                );
            }

            nodes.Add(
                new DialogueNode
                {
                    Key = nodeRow.Key ?? string.Empty,
                    Text = nodeText,
                    When = ConditionOf(nodeRow.ConditionQuest, nodeRow.ConditionState, nodeRow.ConditionMinLevel),
                    Conditions = ConditionsOf(nodeRow.Conditions),
                    Choices = choices.ToImmutable(),
                }
            );
        }

        var next = new DialogueDefinition
        {
            Id = new ContentId<DialogueDefinition>(Id),
            Name = LocalizationKey.Empty,
            Nodes = nodes.ToImmutable(),
        };

        if (_baseRecord is not null && ContentEquality.AreEqual(_baseRecord, next) && edits.Count == 0)
        {
            RefreshIssues();
            return false;
        }

        WorkspaceEdit definitionEdit = IsNew
            ? new AddDefinitionEdit<DialogueDefinition>(next)
            : new UpdateDefinitionEdit<DialogueDefinition>(new ContentId<DialogueDefinition>(Id), next);
        edits.Add(definitionEdit);

        IsApplying = true;
        try
        {
            _session.ApplyAll(edits);
            _baseRecord = next;
            IsNew = false;
            UpdateDraftFromSession();
            // Keep the generated localization keys on the rows so a second edit reuses them.
            var nodeIndex = 0;
            foreach (var nodeRow in _nodes)
            {
                var node = next.Nodes[nodeIndex++];
                nodeRow.TextKey = node.Text;
                var choiceIndex = 0;
                foreach (var choiceRow in nodeRow.Choices)
                {
                    choiceRow.TextKey = node.Choices[choiceIndex].Text;
                    choiceRow.LockedKey = node.Choices[choiceIndex++].LockedText;
                }
            }

            OnPropertyChanged(nameof(IsNew));
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
        finally
        {
            IsApplying = false;
        }

        RefreshNextChoices();
        RefreshIssues();
        EditStaged?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
