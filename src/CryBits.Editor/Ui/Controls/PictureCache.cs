using Avalonia.Media.Imaging;

namespace CryBits.Editor.Ui.Controls;

/// <summary>Decoded images of the game folder, kept until the file changes.</summary>
public sealed class PictureCache : IDisposable
{
    private readonly Dictionary<string, (DateTime Written, Bitmap? Picture)> _pictures = [];

    /// <summary>The picture of a file, or <see langword="null"/> when it is missing or not an image.</summary>
    /// <param name="file">The file.</param>
    public Bitmap? Get(string? file)
    {
        if (file is null || !File.Exists(file))
        {
            return null;
        }

        var written = File.GetLastWriteTimeUtc(file);
        if (_pictures.TryGetValue(file, out var held) && held.Written == written)
        {
            return held.Picture;
        }

        held.Picture?.Dispose();
        var picture = FileImageConverter.Load(file);
        _pictures[file] = (written, picture);
        return picture;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var (_, picture) in _pictures.Values)
        {
            picture?.Dispose();
        }

        _pictures.Clear();
    }
}
