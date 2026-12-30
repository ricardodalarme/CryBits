using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace CryBits.Editor.Panels.Maps;

/// <summary>Turns the key of a theme icon into its picture.</summary>
public sealed class MapIconConverter : IValueConverter
{
    /// <summary>The one converter.</summary>
    public static MapIconConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && Application.Current?.TryGetResource(key, null, out var icon) == true ? icon : null;

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
