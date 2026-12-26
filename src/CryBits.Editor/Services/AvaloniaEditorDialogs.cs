using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace CryBits.Editor.Services;

/// <summary>
/// The Avalonia implementation of the blocking editor dialogs.
/// </summary>
/// <remarks>
/// The dialogs are created in code so no XAML resource is needed for a failure path. Tests use a fake
/// port instead, which keeps the headless session free of modal windows.
/// </remarks>
public sealed class AvaloniaEditorDialogs : IEditorDialogs
{
    /// <inheritdoc />
    public async Task ShowBlockingErrorAsync(
        string title,
        string message,
        CancellationToken ct = default)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = BuildWindow(title, message);
        window.Closed += (_, _) => completion.TrySetResult();
        await ShowAsync(window).ConfigureAwait(true);
        await completion.Task.WaitAsync(ct).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        CancellationToken ct = default)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = BuildWindow(title, message);

        var confirm = new Button
        {
            Content = "Continue",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 8, 0),
        };
        confirm.Click += (_, _) =>
        {
            completion.TrySetResult(true);
            window.Close();
        };

        var cancel = new Button
        {
            Content = "Cancel",
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        cancel.Click += (_, _) =>
        {
            completion.TrySetResult(false);
            window.Close();
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 4,
            Children = { confirm, cancel },
        };

        if (window.Content is Grid grid)
        {
            Grid.SetRow(buttons, 1);
            grid.Children.Add(buttons);
        }

        window.Closed += (_, _) => completion.TrySetResult(false);
        await ShowAsync(window).ConfigureAwait(true);
        return await completion.Task.WaitAsync(ct).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async Task<string?> PickFolderAsync(string title, CancellationToken ct = default)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime
            { MainWindow: { } owner })
        {
            return null;
        }

        var folders = await owner.StorageProvider
            .OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false })
            .ConfigureAwait(true);
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    private static Window BuildWindow(string title, string message)
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(20),
            RowSpacing = 16,
        };

        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetRow(text, 0);
        grid.Children.Add(text);

        return new Window
        {
            Title = title,
            Icon = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Icon,
            Width = 520,
            Height = 220,
            MinWidth = 400,
            MinHeight = 180,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = grid,
        };
    }

    private static Task ShowAsync(Window window)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
            desktop.MainWindow is { } owner)
        {
            return window.ShowDialog(owner);
        }

        window.Show();
        return Task.CompletedTask;
    }
}
