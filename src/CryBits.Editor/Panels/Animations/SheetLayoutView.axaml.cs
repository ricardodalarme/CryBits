using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace CryBits.Editor.Panels.Animations;

/// <summary>How the chosen sheet is cut.</summary>
public sealed partial class SheetLayoutView : UserControl
{
    /// <summary>Creates the view.</summary>
    public SheetLayoutView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private async void OnImportPictures(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(
            new FilePickerOpenOptions
            {
                Title = "Pictures of one character",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg"] }],
            }
        );
        await (
            (DataContext as AnimationSheetCutter)?.ImportPicturesAsync([
                .. files.Select(static file => file.TryGetLocalPath()).OfType<string>(),
            ])
            ?? Task.CompletedTask
        );
    }
}
