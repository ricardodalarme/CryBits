using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using CryBits.Editor.Ui.Controls;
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
        if (
            context.Property is not IImmutablePropertyDescriptor
            || context.Property.PropertyType != typeof(int) && context.Property.PropertyType != typeof(long)
        )
        {
            return null;
        }

        var control = new WholeNumberField { VerticalAlignment = VerticalAlignment.Center };
        if (context.Property.PropertyType == typeof(long))
        {
            control.Minimum = long.MinValue;
            control.Maximum = long.MaxValue;
        }

        if (context.Property.GetCustomAttribute<RangeAttribute>() is { } range)
        {
            // Narrow only: a limit beyond the number's own type would let a value through that cannot be stored.
            control.Minimum = Math.Max(control.Minimum, Limit(range.Minimum));
            control.Maximum = Math.Min(control.Maximum, Limit(range.Maximum));
        }

        control.Value = decimal.TryParse(
            Convert.ToString(context.Property.GetValue(context.Target), CultureInfo.InvariantCulture),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var initial
        )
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
            if (control.IsRejected || control.Value is not { } decimalValue)
            {
                return;
            }

            var next =
                context.Property.PropertyType == typeof(long)
                    ? (object)decimal.ToInt64(decimal.Truncate(decimalValue))
                    : decimal.ToInt32(decimal.Truncate(decimalValue));
            var currentValue = context.Property.GetValue(context.Target);
            if (Equals(currentValue, next))
            {
                ValidateProperty(control, context.Property, context.Target);
                return;
            }

            try
            {
                SetAndRaise(context, control, next);
            }
            catch (ArgumentException exception)
            {
                DataValidationErrors.SetError(control, exception);
            }
        }

        AutomationProperties.SetName(control, context.Property.DisplayName);
        return control;
    }

    private static decimal Limit(object limit) =>
        (decimal)Math.Clamp(Convert.ToDouble(limit, CultureInfo.InvariantCulture), -1e28, 1e28);

    /// <inheritdoc />
    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (
            context.Property is not IImmutablePropertyDescriptor
            || context.Property.PropertyType != typeof(int) && context.Property.PropertyType != typeof(long)
        )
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
