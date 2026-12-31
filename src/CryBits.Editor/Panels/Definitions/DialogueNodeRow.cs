using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>One editable dialogue node.</summary>
public sealed class DialogueNodeRow : ViewModelBase
{
    private readonly DialogueEditorForm _form;

    internal DialogueNodeRow(DialogueEditorForm form)
    {
        _form = form;
        AddChoiceCommand = new RelayCommand(() =>
        {
            form.Edits.AddChoice(this);
            SelectedChoice = Choices.Count > 0 ? Choices[^1] : null;
        });
        RemoveCommand = new RelayCommand(() => form.Edits.RemoveNode(this));
        Choices.CollectionChanged += (_, _) =>
        {
            if (SelectedChoice is null || !Choices.Contains(SelectedChoice))
            {
                SelectedChoice = Choices.Count > 0 ? Choices[0] : null;
            }
        };
    }

    /// <summary>The node key used by choices.</summary>
    public string Key
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The line the NPC says.</summary>
    public string Text
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The localization key behind <see cref="Text"/>.</summary>
    public LocalizationKey? TextKey { get; internal set; }

    /// <summary>The quest the node condition asks about.</summary>
    public ReferenceChoice ConditionQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The quest state the node condition requires.</summary>
    public QuestState ConditionState
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The minimum level the node condition requires.</summary>
    public int ConditionMinLevel
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The choices this node offers.</summary>
    public ObservableCollection<DialogueChoiceRow> Choices { get; } = [];

    /// <summary>The selectable next nodes of the choices.</summary>
    public IReadOnlyList<ReferenceChoice> NextOptions { get; private set; } = [];

    /// <summary>The quest choices offered by the condition.</summary>
    public IReadOnlyList<ReferenceChoice> QuestChoices => _form.QuestChoices;

    /// <summary>The selectable quest states.</summary>
    public IReadOnlyList<QuestState> QuestStates => _form.QuestStates;

    /// <summary>Adds a choice to the node.</summary>
    public RelayCommand AddChoiceCommand { get; }

    /// <summary>The choice edited under the list.</summary>
    public DialogueChoiceRow? SelectedChoice
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Chosen = value is null ? [] : [value];
                OnPropertyChanged(nameof(Chosen));
            }
        }
    }

    /// <summary>The selected choice as a list, so that each choice gets its own fields.</summary>
    public IReadOnlyList<DialogueChoiceRow> Chosen { get; private set; } = [];

    /// <summary>What else must hold for a conversation to start here.</summary>
    public PropertyGridListValue Conditions
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? new PropertyGridListValue([])))
            {
                _form.Commit();
                _conditionsField?.Refresh();
            }
        }
    } = new([]);

    /// <summary>The columns of the conditions list.</summary>
    public IReadOnlyList<FormColumn> ConditionColumns => _form.ConditionColumns;

    /// <summary>Removes the node.</summary>
    public RelayCommand RemoveCommand { get; }

    private ListFieldViewModel? _conditionsField;

    /// <summary>The builder of the conditions.</summary>
    internal ListFieldViewModel ConditionsField =>
        _conditionsField ??= RuleListField.Create(
            "Start condition",
            () => _form.ConditionColumns,
            () => Conditions,
            value => Conditions = value,
            _form.Dialogs
        );

    internal void SetNextOptions(IReadOnlyList<ReferenceChoice> options)
    {
        NextOptions = options;
        OnPropertyChanged(nameof(NextOptions));
    }

    internal void NotifyQuestChoices()
    {
        OnPropertyChanged(nameof(QuestChoices));
        OnPropertyChanged(nameof(ConditionColumns));
    }

    /// <summary>The line as the row has it, staging its words into <paramref name="write"/>.</summary>
    internal DialogueNode Build(DialogueRules rules, Func<LocalizationKey?, string, string, LocalizationKey> write)
    {
        var text = write(TextKey, Text, "text");
        var choices = Choices.Select(choice => choice.Build(rules, write)).ToImmutableArray();
        return new DialogueNode
        {
            Key = Key ?? string.Empty,
            Text = text,
            When = DialogueRules.ConditionOf(ConditionQuest, ConditionState, ConditionMinLevel),
            Conditions = rules.ConditionsOf(Conditions),
            Choices = choices,
        };
    }

    /// <summary>Keeps the text keys a commit generated, so a second edit reuses them.</summary>
    internal void KeepKeys(DialogueNode node)
    {
        TextKey = node.Text;
        for (var index = 0; index < Choices.Count; index++)
        {
            Choices[index].KeepKeys(node.Choices[index]);
        }
    }

    /// <summary>Takes over words that changed in the localization, unless the row holds its own.</summary>
    internal void RefreshTexts(LocalizationSet before, LocalizationSet after)
    {
        if (TextKey is { IsEmpty: false } key && Text == GameText.Read(before, key))
        {
            Text = GameText.Read(after, key);
        }

        foreach (var choice in Choices)
        {
            choice.RefreshTexts(before, after);
        }
    }
}
