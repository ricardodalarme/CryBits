using Avalonia.Media.Imaging;

namespace CryBits.Editor.Rendering;

/// <summary>One decoded image, read again when the file name changes.</summary>
internal sealed class SheetImage : IDisposable
{
    private string? _path;
    private Bitmap? _bitmap;

    public Bitmap? Get(string? path)
    {
        if (path != _path || (_bitmap is null && path is not null))
        {
            Dispose();
            _path = path;
            _bitmap = path is not null && File.Exists(path) ? new Bitmap(path) : null;
        }

        return _bitmap;
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        _path = null;
    }
}
