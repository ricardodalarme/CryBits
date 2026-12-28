using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using CryBits.Editor.Panels.Assets;

namespace CryBits.Editor.Views;

/// <summary>The images and sounds of the game.</summary>
public sealed partial class AssetsModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public AssetsModuleView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AssetsViewModel module || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = "Import",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("Images and sounds")
                    {
                        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.wav", "*.ogg"],
                    },
                ],
            }
        );
        foreach (var file in files)
        {
            if (file.TryGetLocalPath() is { } path)
            {
                await module.ImportAsync(path);
            }
        }
    }
}
