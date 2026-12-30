using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>The effect and condition builder for the editors that are not generated forms.</summary>
internal static class RuleListField
{
    public static ListFieldViewModel Create(
        string label,
        Func<IReadOnlyList<PropertyGridListColumn>> columns,
        Func<PropertyGridListValue> read,
        Action<PropertyGridListValue> write,
        Func<IEditorDialogs?> dialogs
    )
    {
        var binding = new FieldBinding
        {
            Name = label,
            Label = label,
            ValueType = typeof(PropertyGridListValue),
            Columns = columns,
            Read = () => read(),
            Write = value => write((PropertyGridListValue)value!),
        };
        var context = new FieldContext(dialogs, new Dictionary<string, TableStyle>());
        var field = new ListFieldViewModel(binding, context) { IsBare = true };
        field.Refresh();
        return field;
    }
}
