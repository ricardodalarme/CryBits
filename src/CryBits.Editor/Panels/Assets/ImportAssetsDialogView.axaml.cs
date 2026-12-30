using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace CryBits.Editor.Panels.Assets;

/// <summary>Hands the files the maker drops or picks to the dialog.</summary>
public sealed partial class ImportAssetsDialogView : UserControl
{
    /// <summary>Creates the view.</summary>
    public ImportAssetsDialogView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<Border>("Drop")!.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnDrop(object? sender, DragEventArgs e) => Add(e.DataTransfer.TryGetFiles() ?? []);

    private async void Browse_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        Add(
            await storage.OpenFilePickerAsync(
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
            )
        );
    }

    private void Add(IEnumerable<IStorageItem> files) =>
        (DataContext as ImportAssetsDialog)?.Add(files.Select(static file => file.TryGetLocalPath()).OfType<string>());
}
