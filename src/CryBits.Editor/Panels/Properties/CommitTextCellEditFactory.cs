using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Commits a text cell once, when the author leaves the field or presses Enter, so a typed word is one
/// workspace edit and one undo step.
/// </summary>
public sealed class CommitTextCellEditFactory : AbstractCellEditFactory
{
    /// <inheritdoc />
    public override int ImportPriority => base.ImportPriority + 2000;

    /// <inheritdoc />
    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (context.Property is not IImmutablePropertyDescriptor
            || context.Property.PropertyType != typeof(string))
        {
            return null;
        }

        var text = context.Property.GetValue(context.Target) as string ?? string.Empty;
        var control = new TextBox
        {
            Text = text,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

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
            var current = context.Property.GetValue(context.Target) as string ?? string.Empty;
            var next = control.Text ?? string.Empty;
            if (string.Equals(current, next, StringComparison.Ordinal))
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

    /// <inheritdoc />
    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.Property is not IImmutablePropertyDescriptor
            || context.Property.PropertyType != typeof(string))
        {
            return false;
        }

        ValidateProperty(context.CellEdit!, context.Property, context.Target);
        if (context.CellEdit is not TextBox textBox)
        {
            return false;
        }

        textBox.Text = context.Property.GetValue(context.Target) as string ?? string.Empty;
        return true;
    }
}
