using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// A field for a whole number. It accepts only what fits the number behind it and says so under the
/// field when the typed text does not.
/// </summary>
public sealed class WholeNumberField : NumericUpDown
{
    /// <summary>Defines the <see cref="IsRejected"/> property, so a form can refuse to close over it.</summary>
    public static readonly DirectProperty<WholeNumberField, bool> IsRejectedProperty = AvaloniaProperty.RegisterDirect<
        WholeNumberField,
        bool
    >(nameof(IsRejected), static field => field.IsRejected);

    private TextBox? _box;

    /// <summary>Creates a field for the range of a 32-bit number.</summary>
    public WholeNumberField()
    {
        FormatString = "0";
        ParsingNumberStyle = NumberStyles.Integer;
        Increment = 1;
        Minimum = int.MinValue;
        Maximum = int.MaxValue;
    }

    /// <summary>Whether the typed text is not a number the field accepts, so there is nothing to save.</summary>
    public bool IsRejected
    {
        get;
        private set => SetAndRaise(IsRejectedProperty, ref field, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(NumericUpDown);

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _box = e.NameScope.Find<TextBox>("PART_TextBox");
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != TextProperty && change.Property != MinimumProperty && change.Property != MaximumProperty)
        {
            return;
        }

        var rejected =
            Text is { } text
            && (
                !decimal.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number)
                || number < Minimum
                || number > Maximum
            );
        if (rejected)
        {
            var range = (Minimum > int.MinValue, Maximum < int.MaxValue) switch
            {
                (true, true) => FormattableString.Invariant($" from {Minimum} to {Maximum}"),
                (true, false) => FormattableString.Invariant($", {Minimum} or more"),
                _ => string.Empty,
            };
            var message = $"Not saved. Enter a whole number{range}.";
            var error = new DataValidationException(message);
            DataValidationErrors.SetError(this, error);

            // The number field draws no errors of its own; its text box does.
            if (_box is not null)
            {
                DataValidationErrors.SetError(_box, error);
            }

            // The mark beside the text only explains itself when pointed at, so the status bar says it too.
            if (TopLevel.GetTopLevel(this)?.DataContext is ShellViewModel shell)
            {
                shell.StatusMessage = $"{AutomationProperties.GetName(this)}: {message}";
            }
        }
        else if (IsRejected)
        {
            DataValidationErrors.ClearErrors(this);
            if (_box is not null)
            {
                DataValidationErrors.ClearErrors(_box);
            }
        }

        IsRejected = rejected;
    }
}
