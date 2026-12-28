using Avalonia.Controls;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Builds the searchable reference picker for fields that expose <see cref="PropertyGridField.Choices"/>.
/// </summary>
public sealed class ReferencePickerCellEditFactory : AbstractCellEditFactory
{
    /// <inheritdoc />
    public override int ImportPriority => base.ImportPriority + 2000;

    /// <inheritdoc />
    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (
            context.Property is not IImmutablePropertyDescriptor descriptor
            || descriptor.Field.Choices is not { } choices
            || context.Property.PropertyType != typeof(ReferenceChoice)
        )
        {
            return null;
        }

        var current = context.Property.GetValue(context.Target) as ReferenceChoice ?? ReferenceChoice.None;
        var picker = new ReferencePickerControl(
            descriptor.Field.DisplayName,
            choices,
            descriptor.Field.CanClear,
            current
        );
        picker.ChoiceCommitted += (_, choice) => SetAndRaise(context, picker, choice ?? ReferenceChoice.None);
        return picker;
    }

    /// <inheritdoc />
    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (
            context.Property is not IImmutablePropertyDescriptor descriptor
            || descriptor.Field.Choices is null
            || context.Property.PropertyType != typeof(ReferenceChoice)
        )
        {
            return false;
        }

        ValidateProperty(context.CellEdit!, context.Property, context.Target);
        if (context.CellEdit is not ReferencePickerControl picker)
        {
            return false;
        }

        picker.SetValue(context.Property.GetValue(context.Target) as ReferenceChoice);
        return true;
    }
}
