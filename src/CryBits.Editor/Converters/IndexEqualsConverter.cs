using Avalonia.Data.Converters;
using System.Globalization;

namespace CryBits.Editor.Converters;

/// <summary>Returns whether an integer equals the converter parameter, for toggle-button state.</summary>
public sealed class IndexEqualsConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int index
        && parameter is not null
        && int.TryParse(parameter.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expected)
        && index == expected;

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Avalonia.Data.BindingOperations.DoNothing;
}
