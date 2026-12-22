using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using PropertyModels.Extensions;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Commits a whole-number cell when the author leaves the field or presses Enter, so typing or
/// stepping through a value is one workspace edit and one undo step.
/// </summary>
public sealed class CommitIntegerCellEditFactory : AbstractCellEditFactory
{
    /// <inheritdoc />
    public override int ImportPriority => base.ImportPriority + 2000;

    /// <inheritdoc />
    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (context.Property is not IImmutablePropertyDescriptor
            || context.Property.PropertyType != typeof(int))
        {
            return null;
        }

        var control = new NumericUpDown
        {
            FormatString = "0",
            ParsingNumberStyle = NumberStyles.Integer,
            Increment = 1,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (context.Property.GetCustomAttribute<RangeAttribute>() is { } range)
        {
            control.Minimum = Convert.ToDecimal(range.Minimum, CultureInfo.InvariantCulture);
            control.Maximum = Convert.ToDecimal(range.Maximum, CultureInfo.InvariantCulture);
        }

        control.Value = decimal.TryParse(
            Convert.ToString(context.Property.GetValue(context.Target), CultureInfo.InvariantCulture),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var initial)
            ? initial
            : 0;

        control.LostFocus += (_, _) => Commit();
        control.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            Commit();
            e.Handled = true;
        };

        void Commit()
        {
            if (control.Value is not { } decimalValue)
            {
                return;
            }

            var next = decimal.ToInt32(decimal.Truncate(decimalValue));
            var current = (int)context.Property.GetValue(context.Target)!;
            if (current == next)
            {
                ValidateProperty(control, context.Property, context.Target);
                return;
            }

            SetAndRaise(context, control, next);
        }

        AutomationProperties.SetName(control, context.Property.DisplayName);
        return control;
    }

    /// <inheritdoc />
    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.Property is not IImmutablePropertyDescriptor
            || context.Property.PropertyType != typeof(int))
        {
            return false;
        }

        ValidateProperty(context.CellEdit!, context.Property, context.Target);
        if (context.CellEdit is not NumericUpDown control)
        {
            return false;
        }

        control.Value = Convert.ToDecimal(context.Property.GetValue(context.Target), CultureInfo.InvariantCulture);
        return true;
    }
}
