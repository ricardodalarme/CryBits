using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Core.Time;
using Nox.Avalonia;

namespace CryBits.Editor.Ui.Controls;

/// <summary>
/// A field for a whole number, shown in the unit <see cref="Counts"/> names. It accepts only what fits the number
/// behind it and says so under the field when the typed text does not.
/// </summary>
public sealed class WholeNumberField : UnitField
{
    /// <summary>Defines the <see cref="IsRejected"/> property, so a form can refuse to close over it.</summary>
    public static readonly DirectProperty<WholeNumberField, bool> IsRejectedProperty = AvaloniaProperty.RegisterDirect<
        WholeNumberField,
        bool
    >(nameof(IsRejected), static field => field.IsRejected);

    private TextBox? _box;

    /// <summary>Defines the <see cref="Counts"/> property.</summary>
    public static readonly StyledProperty<FormUnit> CountsProperty = AvaloniaProperty.Register<
        WholeNumberField,
        FormUnit
    >(nameof(Counts));

    /// <summary>Creates a field for the range of a 32-bit number.</summary>
    public WholeNumberField()
    {
        // The style key is the number box's, so a style can only find this field by a class.
        Classes.Add("whole");
        IsWholeValue = true;
        FormatString = "0";
        ParsingNumberStyle = NumberStyles.Integer;
        // Only a scaled number needs the unit field's conversion; a plain one refuses a fraction.
        TextConverter = null;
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

    /// <summary>What the number counts.</summary>
    public FormUnit Counts
    {
        get => GetValue(CountsProperty);
        set => SetValue(CountsProperty, value);
    }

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
        if (change.Property == CountsProperty)
        {
            (Factor, Unit) = Counts switch
            {
                FormUnit.Ticks => (TickRate.DefaultHertz, "s"),
                FormUnit.Milliseconds => (1000, "s"),
                FormUnit.Seconds => (1, "s"),
                FormUnit.Pixels => (1, "px"),
                FormUnit.Hours => (1, "h"),
                FormUnit.Minutes => (1, "min"),
                FormUnit.Percent => (1, "%"),
                FormUnit.PerMille => (10, "%"),
                FormUnit.PixelsPerSecond => (1, "px/s"),
                FormUnit.Tiles => (1, "tiles"),
                FormUnit.Speed => ((double)WorldUnits.PerTile / TickRate.DefaultHertz, "tiles/s"),
                _ => (1, null),
            };
            TextConverter = Factor == 1 || TextConverter is not { } scale ? null : new Guarded(scale);
        }

        if (change.Property != TextProperty && change.Property != MinimumProperty && change.Property != MaximumProperty)
        {
            return;
        }

        var rejected = Text is { } text && !Accepts(text);
        if (rejected)
        {
            var (factor, unit) = (Scale, Unit is { } word ? " " + word : string.Empty);
            string Shown(decimal stored) => (stored / factor).ToString("0.###", CultureInfo.InvariantCulture) + unit;
            var range = (Minimum > int.MinValue, Maximum < int.MaxValue) switch
            {
                (true, true) => $" from {Shown(Minimum)} to {Shown(Maximum)}",
                (true, false) => $", {Shown(Minimum)} or more",
                _ => string.Empty,
            };
            var message = $"Not saved. Enter a {(factor == 1 ? "whole number" : "number")}{range}.";
            var error = new DataValidationException(message);
            DataValidationErrors.SetError(this, error);

            // The number field draws no errors of its own; its text box does.
            if (_box is not null)
            {
                DataValidationErrors.SetError(_box, error);
            }

            // The mark beside the text only explains itself when pointed at, so the status bar says it too.
            if (TopLevel.GetTopLevel(this)?.DataContext is IStatusLine shell)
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

    private decimal Scale => (decimal)Factor;

    // A number with a scale of its own may have a fraction; it is rounded to what is stored.
    private bool Accepts(string text)
    {
        var typed = text.Trim();
        if (Unit is { Length: > 0 } unit && typed.EndsWith(unit, StringComparison.CurrentCultureIgnoreCase))
        {
            typed = typed[..^unit.Length].TrimEnd();
        }

        if (!decimal.TryParse(typed, NumberStyles.Float | NumberStyles.AllowThousands, NumberFormat, out var number))
        {
            return false;
        }

        // Far out of range is refused before it can overflow.
        if (Math.Abs(number) > long.MaxValue)
        {
            return number >= Minimum && number <= Maximum;
        }

        var stored = Math.Round(number * Scale, MidpointRounding.AwayFromZero);
        return (Factor != 1 || number == decimal.Truncate(number)) && stored >= Minimum && stored <= Maximum;
    }

    // The unit field's conversion overflows on a number too long to hold; the control only expects bad text.
    private sealed class Guarded(IValueConverter inner) : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            try
            {
                return inner.Convert(value, targetType, parameter, culture);
            }
            catch (OverflowException exception)
            {
                throw new FormatException(exception.Message, exception);
            }
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            inner.ConvertBack(value, targetType, parameter, culture);
    }
}
