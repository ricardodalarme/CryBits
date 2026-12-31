using System.Collections.ObjectModel;
using CryBits.Content.Definitions.Events;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The selected command: its conditions, effects, fields and what it names.</summary>
public sealed class EventCommandViewModel : EventPartViewModel
{
    internal EventCommandViewModel(EventDocument document, Func<IEditorDialogs?> dialogs)
        : base(document)
    {
        References = new EventReferenceViewModel(document);
        Actors = new EventActorViewModel(document);
        ConditionsField = RuleListField.Create(
            "Condition",
            () => document.Rules.ConditionColumns,
            () => Conditions,
            v => Conditions = v,
            dialogs
        );
        EffectsField = RuleListField.Create(
            "Effect",
            () => document.Rules.EffectColumns,
            () => Effects,
            v => Effects = v,
            dialogs
        );
        document.LineSelected += (_, _) =>
        {
            Rebuild();
            OnPropertyChanged(string.Empty);
        };
    }

    public EventReferenceViewModel References { get; }

    public EventActorViewModel Actors { get; }

    /// <summary>The record-driven fields of a selected custom game command.</summary>
    public ObservableCollection<CustomCommandField> CustomFields { get; } = [];

    /// <summary>Whether the selected command is a custom game command with editable record fields.</summary>
    public bool HasCustomFields => CustomFields.Count > 0;

    /// <summary>Whether the selected line does effects.</summary>
    public bool HasEffects => Line is { IsHeader: false, Command: EffectsCommand };

    /// <summary>What the selected line does.</summary>
    public PropertyGridListValue Effects
    {
        get => Document.Rules.EffectValue(Line?.Command is EffectsCommand command ? command.Effects : []);
        set
        {
            if (!Document.Loading && HasEffects && Line is { } line)
            {
                Replace(line.Block, line.Index, new EffectsCommand(Document.Rules.EffectsOf(value)), []);
            }
        }
    }

    /// <summary>Whether the selected line has conditions of its own.</summary>
    public bool HasConditions => Choice is not null || Line is { IsHeader: false, Command: IfCommand };

    /// <summary>When the selected if or answer applies.</summary>
    public PropertyGridListValue Conditions
    {
        get =>
            Document.Rules.ConditionValue(
                Choice?.Conditions ?? (Line?.Command is IfCommand branch ? branch.Conditions : [])
            );
        set
        {
            if (Document.Loading || !HasConditions || Line is not { } line)
            {
                return;
            }

            var conditions = Document.Rules.ConditionsOf(value);
            if (Choice is { } choice && line.Command is ChoicesCommand owner)
            {
                var changed = owner with
                {
                    Choices = owner.Choices.SetItem(line.Block[^1].Branch, choice with { Conditions = conditions }),
                };
                Replace(line.Block[..^1], line.Block[^1].Index, changed, []);
            }
            else if (line.Command is IfCommand branch)
            {
                Replace(line.Block, line.Index, branch with { Conditions = conditions }, []);
            }
        }
    }

    /// <summary>The builder of the conditions of the selected command.</summary>
    internal ListFieldViewModel ConditionsField { get; }

    /// <summary>The builder of the effects of the selected command.</summary>
    internal ListFieldViewModel EffectsField { get; }

    private void RebuildCustomFields()
    {
        CustomFields.Clear();
        if (
            Line is not { IsHeader: false, Command: { } command } selected
            || !EventCommandKinds.IsCustomCommand(command)
        )
        {
            return;
        }

        var fields = RuleFields.Describe(command.GetType());
        foreach (var field in fields)
        {
            var current = RecordAccess.GetPath(command, field.Path);
            var text = current switch
            {
                null => string.Empty,
                IFormattable formattable => formattable.ToString(
                    null,
                    System.Globalization.CultureInfo.InvariantCulture
                ),
                _ => current.ToString() ?? string.Empty,
            };
            CustomFields.Add(
                new CustomCommandField(field.Label, field.Path, text, next => ApplyCustomField(selected, field, next))
            );
        }
    }

    private void ApplyCustomField(EventLine selected, RuleField field, string text)
    {
        if (Document.Loading || selected.Command is not { } command)
        {
            return;
        }

        object? value;
        try
        {
            value =
                string.IsNullOrEmpty(text)
                && (!field.ValueType.IsValueType || Nullable.GetUnderlyingType(field.ValueType) is not null)
                    ? null
                    : RecordAccess.Coerce(text, field.ValueType);
        }
        catch (Exception exception)
            when (exception is ArgumentException or FormatException or InvalidOperationException)
        {
            return;
        }

        try
        {
            var updated = field.Path.Contains('.', StringComparison.Ordinal)
                ? (EventCommand)RecordAccess.SetPath(command, field.Path, value)
                : (EventCommand)RecordAccess.SetMember(command, field.Path, value);
            Replace(selected.Block, selected.Index, updated, []);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // Keep the previous value when the field cannot accept the typed text.
        }
    }

    private void Rebuild()
    {
        RebuildCustomFields();
        if (Document.Rules.ConditionColumns.Count > 0)
        {
            ConditionsField.Refresh();
            EffectsField.Refresh();
        }
    }

    protected override void OnShown()
    {
        Rebuild();
        base.OnShown();
    }
}
