using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Views;

/// <summary>The character animations of the game.</summary>
public sealed partial class AnimationsModuleView : UserControl
{
    // The game runs at 30 ticks a second.
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1d / TickRate.DefaultHertz) };

    /// <summary>Creates the view.</summary>
    public AnimationsModuleView()
    {
        AvaloniaXamlLoader.Load(this);
        _clock.Tick += (_, _) => (DataContext as AnimationsViewModel)?.Advance();
        this.FindControl<SheetPictureControl>("Sheet")!.Picked += (_, at) =>
            (DataContext as AnimationsViewModel)?.PickPicture(at.X, at.Y);
        this.FindControl<AnchorControl>("Anchor")!.Picked += (_, at) =>
            (DataContext as AnimationsViewModel)?.PlacePoint(at.X, at.Y);
    }

    private async void OnImportPictures(object? sender, RoutedEventArgs e)
    {
        if (
            DataContext is not AnimationsViewModel { ImportPictures: { } import }
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage
        )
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
        string[] paths = [.. files.Select(static file => file.TryGetLocalPath()).OfType<string>()];
        if (paths.Length > 0)
        {
            await import(paths);
        }
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _clock.Start();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _clock.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
