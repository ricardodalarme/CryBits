using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Views;

/// <summary>The editor window. Closing it asks before unsaved changes are lost.</summary>
public sealed partial class ShellWindow : Window
{
    private bool _closeConfirmed;
    private bool _asking;

    /// <summary>Creates the window for the XAML runtime loader and the previewer.</summary>
    public ShellWindow() => AvaloniaXamlLoader.Load(this);

    /// <summary>Creates the window for one shell view model.</summary>
    public ShellWindow(ShellViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
    }

    /// <inheritdoc />
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || DataContext is not ShellViewModel shell)
        {
            return;
        }

        if (_closeConfirmed || !shell.IsDirty)
        {
            shell.StopPlayback();
            return;
        }

        e.Cancel = true;
        if (_asking)
        {
            return;
        }

        _asking = true;
        var close = await shell.ConfirmCloseAsync();
        _asking = false;
        if (close)
        {
            shell.StopPlayback();
            _closeConfirmed = true;
            Close();
        }
    }
}
