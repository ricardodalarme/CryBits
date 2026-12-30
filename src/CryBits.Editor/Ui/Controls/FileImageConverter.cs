using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace CryBits.Editor.Ui.Controls;

/// <summary>A picture file's path as an image, or nothing when the file cannot be read.</summary>
public sealed class FileImageConverter : IValueConverter
{
    /// <summary>The shared converter.</summary>
    public static FileImageConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string picture)
        {
            return null;
        }

        var (path, part) = PictureCrop.Read(picture);
        return Load(path) is not { } bitmap ? null
            : part is { } shown && new PixelRect(bitmap.PixelSize).Contains(shown) ? new CroppedBitmap(bitmap, shown)
            : bitmap;
    }

    /// <summary>The image of a file, or <see langword="null"/> when it cannot be read.</summary>
    /// <param name="path">The file.</param>
    public static Bitmap? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return new Bitmap(path);
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
