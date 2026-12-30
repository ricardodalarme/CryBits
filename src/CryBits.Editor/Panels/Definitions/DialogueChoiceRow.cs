using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Localization;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>One answer a player may give on a dialogue node.</summary>
public sealed class DialogueChoiceRow : ViewModelBase
{
    private readonly DialogueEditorForm _form;

    internal DialogueChoiceRow(DialogueEditorForm form, DialogueNodeRow node)
    {
        _form = form;
        RemoveCommand = new RelayCommand(() => form.RemoveChoice(node, this));
    }

    /// <summary>The words of the answer.</summary>
    public string Text
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The localization key behind <see cref="Text"/>.</summary>
    public LocalizationKey? TextKey { get; internal set; }

    public override string ToString() => Text.Length == 0 ? "(no text)" : Text;

    /// <summary>Why the answer cannot be picked; empty hides it instead.</summary>
    public string LockedText
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The localization key behind <see cref="LockedText"/>.</summary>
    public LocalizationKey? LockedKey { get; internal set; }

    /// <summary>The quest the condition asks about.</summary>
    public ReferenceChoice ConditionQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The quest state the condition requires.</summary>
    public QuestState ConditionState
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The minimum level the condition requires.</summary>
    public int ConditionMinLevel
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The node said next, or the "end conversation" choice.</summary>
    public ReferenceChoice Next
    {
        get;
        set => SetProperty(ref field, value ?? new ReferenceChoice(null, "End conversation"));
    } = new(null, "End conversation");

    /// <summary>Whether the answer opens the NPC's shop.</summary>
    public bool OpensShop
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The quest the answer accepts.</summary>
    public ReferenceChoice StartsQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The quest the answer hands in.</summary>
    public ReferenceChoice FinishesQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The selectable next nodes.</summary>
    public IReadOnlyList<ReferenceChoice> NextOptions { get; private set; } = [];

    /// <summary>The selectable quests.</summary>
    public IReadOnlyList<ReferenceChoice> QuestChoices => _form.QuestChoices;

    /// <summary>The selectable quest states.</summary>
    public IReadOnlyList<QuestState> QuestStates => _form.QuestStates;

    /// <summary>What else must hold for the answer to be offered.</summary>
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

    /// <summary>What happens when the answer is chosen.</summary>
    public PropertyGridListValue Effects
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? new PropertyGridListValue([])))
            {
                _form.Commit();
                _effectsField?.Refresh();
            }
        }
    } = new([]);

    /// <summary>The columns of the conditions list.</summary>
    public IReadOnlyList<PropertyGridListColumn> ConditionColumns => _form.ConditionColumns;

    /// <summary>The columns of the effects list.</summary>
    public IReadOnlyList<PropertyGridListColumn> EffectColumns => _form.EffectColumns;

    /// <summary>Removes the choice.</summary>
    public RelayCommand RemoveCommand { get; }

    private ListFieldViewModel? _conditionsField;

    /// <summary>The builder of the conditions.</summary>
    internal ListFieldViewModel ConditionsField =>
        _conditionsField ??= RuleListField.Create(
            "Choice condition",
            () => _form.ConditionColumns,
            () => Conditions,
            value => Conditions = value,
            _form.Dialogs
        );

    private ListFieldViewModel? _effectsField;

    /// <summary>The builder of the effects.</summary>
    internal ListFieldViewModel EffectsField =>
        _effectsField ??= RuleListField.Create(
            "Choice effect",
            () => _form.EffectColumns,
            () => Effects,
            value => Effects = value,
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
        OnPropertyChanged(nameof(EffectColumns));
    }
}
