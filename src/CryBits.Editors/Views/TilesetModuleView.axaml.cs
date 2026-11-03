using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using CryBits.Editors.Modules.Tilesets;

namespace CryBits.Editors.Views;

/// <summary>
/// The Tilesets module: image import, atlas preview, tile grid authoring, and asset usage.
/// </summary>
public sealed partial class TilesetModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public TilesetModuleView() => AvaloniaXamlLoader.Load(this);

    private async void ImportImage_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TilesetEditorViewModel module)
        {
            return;
        }

        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import image asset",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Images")
                {
                    Patterns = ["*.png", "*.jpg", "*.jpeg"],
                    MimeTypes = ["image/png", "image/jpeg"],
                },
            ],
        });

        if (files.Count == 0)
        {
            return;
        }

        var file = files[0];
        try
        {
            await using var stream = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            module.Import(file.Name, buffer.ToArray());
        }
        catch (IOException exception)
        {
            module.ReportStatus(FormattableString.Invariant($"The image could not be read: {exception.Message}"));
        }
        catch (UnauthorizedAccessException exception)
        {
            module.ReportStatus(FormattableString.Invariant($"The image could not be read: {exception.Message}"));
        }
    }
}
