using System.Globalization;
using Avalonia;

namespace CryBits.Editor.Ui.Controls;

/// <summary>A picture given as a file and, optionally, the part of it to show: <c>file|x,y,width,height</c>.</summary>
internal static class PictureCrop
{
    private const char Separator = '|';

    public static string Of(string file, int x, int y, int width, int height) =>
        string.Create(CultureInfo.InvariantCulture, $"{file}{Separator}{x},{y},{width},{height}");

    public static (string File, PixelRect? Part) Read(string picture)
    {
        var at = picture.LastIndexOf(Separator, StringComparison.Ordinal);
        if (at < 0)
        {
            return (picture, null);
        }

        var numbers = picture[(at + 1)..].Split(',');
        return
            numbers.Length == 4
            && numbers.All(static number => int.TryParse(number, CultureInfo.InvariantCulture, out _))
            ? (picture[..at], new PixelRect(Parse(numbers[0]), Parse(numbers[1]), Parse(numbers[2]), Parse(numbers[3])))
            : (picture, null);
    }

    private static int Parse(string number) => int.Parse(number, CultureInfo.InvariantCulture);
}
