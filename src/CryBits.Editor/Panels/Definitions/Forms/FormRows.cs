using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>Changes cells of one row of a list field, the same way typing in them would.</summary>
internal static class FormRows
{
    /// <summary>Writes the cells as one change.</summary>
    /// <param name="form">The form.</param>
    /// <param name="list">The list field.</param>
    /// <param name="row">The row, counted from 0.</param>
    /// <param name="cells">The columns and their new values.</param>
    internal static void Set(DefinitionForm form, string list, int row, params (string Column, int Value)[] cells)
    {
        if (form.GetValue(list) is not PropertyGridListValue value || row >= value.Rows.Count)
        {
            return;
        }

        var columns = (form.Field(list).ListColumns ?? []).Select(static column => column.Name).ToList();
        var rows = value.Rows.Select(static item => new PropertyGridListRow([.. item.Values])).ToList();
        foreach (var (column, number) in cells)
        {
            rows[row].Values[columns.IndexOf(column)] = number;
        }

        form.SetValue(list, new PropertyGridListValue(rows));
    }
}
