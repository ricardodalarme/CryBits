using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>When the page runs.</summary>
public sealed class EventPageConditionsViewModel : EventPartViewModel
{
    internal EventPageConditionsViewModel(EventDocument document, Func<IEditorDialogs?> dialogs)
        : base(document)
    {
        PageConditionsField = RuleListField.Create(
            "Page condition",
            () => document.Rules.ConditionColumns,
            () => PageConditions,
            v => PageConditions = v,
            dialogs
        );
    }

    /// <summary>When the page applies.</summary>
    public PropertyGridListValue PageConditions
    {
        get => Document.Rules.ConditionValue(Page is { } page ? page.Conditions : []);
        set
        {
            if (!Document.Loading && Definition is not null && Page is { } page)
            {
                var changed = page with { Conditions = Document.Rules.ConditionsOf(value) };
                Stage(Definition with { Pages = Definition.Pages.SetItem(Document.PageIndex, changed) }, []);
            }
        }
    }

    /// <summary>The builder of the conditions of the page.</summary>
    internal ListFieldViewModel PageConditionsField { get; }

    protected override void OnShown()
    {
        if (Document.Rules.ConditionColumns.Count > 0)
        {
            PageConditionsField.Refresh();
        }

        base.OnShown();
    }
}
