using Avalonia.Controls;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Builds the row-list editor for fields that expose <see cref="PropertyGridField.ListColumns"/>.
/// </summary>
public sealed class DefinitionListCellEditFactory : AbstractCellEditFactory
{
    /// <inheritdoc />
    public override int ImportPriority => base.ImportPriority + 2100;

    /// <inheritdoc />
    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (
            context.Property is not IImmutablePropertyDescriptor descriptor
            || descriptor.Field.ListColumns is not { } columns
            || context.Property.PropertyType != typeof(PropertyGridListValue)
        )
        {
            return null;
        }

        var current =
            context.Property.GetValue(context.Target) as PropertyGridListValue ?? new PropertyGridListValue([]);
        var control = new DefinitionListControl(descriptor.Field.DisplayName, columns, current);
        control.ValueCommitted += (_, value) =>
        {
            try
            {
                SetAndRaise(context, control, value);
            }
            catch (ArgumentException)
            {
                control.SetValue(context.Property.GetValue(context.Target) as PropertyGridListValue);
            }
        };
        return control;
    }

    /// <inheritdoc />
    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (
            context.Property is not IImmutablePropertyDescriptor descriptor
            || descriptor.Field.ListColumns is null
            || context.Property.PropertyType != typeof(PropertyGridListValue)
        )
        {
            return false;
        }

        ValidateProperty(context.CellEdit!, context.Property, context.Target);
        if (context.CellEdit is not DefinitionListControl control)
        {
            return false;
        }

        control.SetValue(context.Property.GetValue(context.Target) as PropertyGridListValue);
        return true;
    }
}
