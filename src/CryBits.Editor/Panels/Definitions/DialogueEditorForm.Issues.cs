using System.Collections.Immutable;
using CryBits.Content.Definitions.Quests;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class DialogueEditorForm : ViewModelBase
{
    /// <summary>Raised when the form's diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>The form warnings and errors.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues { get; private set; } = [];

    private void RefreshIssues()
    {
        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        var keys = _nodes
            .Select(static node => node.Key?.Trim() ?? string.Empty)
            .Where(static key => key.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<Guid> questIds = _draft is null
            ? []
            : [.. _draft.Definitions.Get<QuestDefinition>().Items.Select(static quest => quest.Id.Value)];
        var hasEnd = _nodes.Count == 0 || _nodes.Any(static node => node.Choices.Count == 0);
        foreach (var node in _nodes)
        {
            CheckQuest(node.ConditionQuest);
            foreach (var choice in node.Choices)
            {
                CheckQuest(choice.ConditionQuest);
                CheckQuest(choice.StartsQuest);
                CheckQuest(choice.FinishesQuest);
                if (!choice.Next.IsNone)
                {
                    if (string.IsNullOrEmpty(choice.Next.Id))
                    {
                        hasEnd = true;
                    }
                    else if (!keys.Contains(choice.Next.Id))
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.BrokenChoiceTarget,
                                FormattableString.Invariant(
                                    $"A choice of node '{node.Key}' goes to '{choice.Next.Id}', but no node has that key."
                                )
                            )
                        );
                    }
                    else
                    {
                        // A choice that jumps to a node is not itself an ending.
                    }
                }
                else
                {
                    hasEnd = true;
                }

                if (QuestOf(choice.StartsQuest) is not null && QuestOf(choice.FinishesQuest) is not null)
                {
                    builder.Add(
                        new DefinitionFormIssue(
                            DefinitionFormIssue.StartAndFinish,
                            FormattableString.Invariant(
                                $"A choice of node '{node.Key}' cannot both start and finish a quest."
                            )
                        )
                    );
                }
            }
        }

        if (_nodes.Count > 0 && !hasEnd)
        {
            builder.Add(
                new DefinitionFormIssue(
                    DefinitionFormIssue.ChoiceWithoutEnd,
                    "Every choice continues to another node; add a choice that ends the conversation or a node with no choices."
                )
            );
        }

        foreach (var node in DialogueReach.Unreachable(_nodes))
        {
            builder.Add(
                new DefinitionFormIssue(
                    DefinitionFormIssue.UnreachableLine,
                    FormattableString.Invariant(
                        $"Line '{node.Key}' can never be reached. Make a choice lead to it, or remove it."
                    )
                )
            );
        }

        Issues = builder.ToImmutable();
        OnPropertyChanged(nameof(Issues));
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);

        void CheckQuest(ReferenceChoice choice)
        {
            if (choice is null || choice.IsNone || !Guid.TryParse(choice.Id, out var id))
            {
                return;
            }

            if (!questIds.Contains(id))
            {
                builder.Add(
                    new DefinitionFormIssue(
                        DefinitionFormIssue.MissingReference,
                        FormattableString.Invariant(
                            $"The dialogue references the quest '{id:D}', which does not exist in the quest catalog."
                        )
                    )
                );
            }
        }
    }
}
