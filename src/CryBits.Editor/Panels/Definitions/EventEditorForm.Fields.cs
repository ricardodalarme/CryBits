using System.Collections.ObjectModel;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    /// <summary>The record-driven fields of a selected custom game command.</summary>
    public ObservableCollection<CustomCommandField> CustomFields { get; } = [];

    /// <summary>Whether the selected command is a custom game command with editable record fields.</summary>
    public bool HasCustomFields => CustomFields.Count > 0;

    /// <summary>Whether the selected line has words to type.</summary>
    public bool HasText =>
        Choice is not null
        || Line is { IsHeader: false, Command: SayCommand or NoticeCommand or ChoicesCommand or TitleCommand };

    /// <summary>The words of the selected line.</summary>
    public string Text
    {
        get =>
            Choice is { } choice
                ? Read(choice.Text)
                : Line?.Command switch
                {
                    SayCommand say => Read(say.Text),
                    NoticeCommand notice => Read(notice.Text),
                    ChoicesCommand question => Read(question.Text),
                    TitleCommand title => title.Title.IsEmpty ? string.Empty : Read(title.Title),
                    _ => string.Empty,
                };
        set
        {
            if (_loading || !HasText || value is null || value == Text || Line is not { } line)
            {
                return;
            }

            // Only a title may be emptied: that takes it away.
            if (string.IsNullOrWhiteSpace(value))
            {
                if (Choice is null && line.Command is TitleCommand { Title.IsEmpty: false })
                {
                    Replace(line.Block, line.Index, new TitleCommand(default), []);
                }

                return;
            }

            var edits = new List<WorkspaceEdit>();
            if (Choice is { } choice && line.Command is ChoicesCommand owner)
            {
                var changed = owner with
                {
                    Choices = owner.Choices.SetItem(
                        line.Block[^1].Branch,
                        choice with
                        {
                            Text = Write(choice.Text, value, "choice", edits),
                        }
                    ),
                };
                Replace(line.Block[..^1], line.Block[^1].Index, changed, edits);
                return;
            }

            EventCommand? next = line.Command switch
            {
                SayCommand say => new SayCommand(Write(say.Text, value, "text", edits)),
                NoticeCommand notice => new NoticeCommand(Write(notice.Text, value, "notice", edits)),
                ChoicesCommand question => question with { Text = Write(question.Text, value, "question", edits) },
                TitleCommand title => new TitleCommand(Write(title.Title, value, "title", edits)),
                _ => null,
            };
            if (next is not null)
            {
                Replace(line.Block, line.Index, next, edits);
            }
        }
    }

    /// <summary>Whether the selected line waits.</summary>
    public bool HasTicks => Line is { IsHeader: false, Command: WaitCommand };

    /// <summary>How long it waits; the game runs 30 ticks a second.</summary>
    public int Ticks
    {
        get => Line?.Command is WaitCommand wait ? wait.Ticks : 1;
        set
        {
            if (!_loading && HasTicks && value != Ticks && Line is { } line)
            {
                Replace(line.Block, line.Index, new WaitCommand(value), []);
            }
        }
    }

    /// <summary>Whether the selected line does effects.</summary>
    public bool HasEffects => Line is { IsHeader: false, Command: EffectsCommand };

    /// <summary>What the selected line does.</summary>
    public PropertyGridListValue Effects
    {
        get => EffectValue(Line?.Command is EffectsCommand command ? command.Effects : []);
        set
        {
            if (!_loading && HasEffects && Line is { } line)
            {
                Replace(line.Block, line.Index, new EffectsCommand(EffectsOf(value)), []);
            }
        }
    }

    /// <summary>Whether the selected line has conditions of its own.</summary>
    public bool HasConditions => Choice is not null || Line is { IsHeader: false, Command: IfCommand };

    /// <summary>When the selected if or answer applies.</summary>
    public PropertyGridListValue Conditions
    {
        get => ConditionValue(Choice?.Conditions ?? (Line?.Command is IfCommand branch ? branch.Conditions : []));
        set
        {
            if (_loading || !HasConditions || Line is not { } line)
            {
                return;
            }

            var conditions = ConditionsOf(value);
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

    private void RebuildCustomFields()
    {
        CustomFields.Clear();
        if (Line is not { IsHeader: false, Command: { } command } selected || !IsCustomCommand(command))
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
        if (_loading || selected.Command is not { } command)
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
}
