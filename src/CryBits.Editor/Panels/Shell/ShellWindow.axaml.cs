using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Shell;

/// <summary>
/// The editor window: small and fixed for the start screen, large and resizable for a workspace. Closing it
/// asks before unsaved changes are lost.
/// </summary>
public sealed partial class ShellWindow : Window
{
    private static readonly Size StartSize = new(720, 478);
    private static readonly Size MinWorkspaceSize = new(1024, 640);
    private static readonly Size WorkspaceSize = new(1440, 900);

    private bool? _showsStart;
    private bool _closeConfirmed;
    private bool _asking;

    /// <summary>Creates the window for the XAML runtime loader and the previewer.</summary>
    public ShellWindow()
    {
        AvaloniaXamlLoader.Load(this);

        // Before the focused control: a text box would otherwise keep Ctrl+Z for its own text and leave
        // the project changed while the field shows the old value.
        AddHandler(KeyDownEvent, OnUndoKeys, RoutingStrategies.Tunnel);

        // Coming back to the editor is when another program's changes matter.
        Activated += async (_, _) =>
        {
            if (DataContext is EditorViewModel { Workspace: { } shell })
            {
                await shell.Projects.ReloadIfChangedOutsideAsync();
            }
        };
    }

    /// <summary>Creates the window for one editor.</summary>
    public ShellWindow(EditorViewModel viewModel)
        : this()
    {
        DataContext = viewModel;
        viewModel.Window = this;
        viewModel.PropertyChanged += OnEditorChanged;
        FitScreen(viewModel);
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (DataContext is EditorViewModel editor)
        {
            editor.PropertyChanged -= OnEditorChanged;
        }
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorViewModel.Content) && sender is EditorViewModel editor)
        {
            FitScreen(editor);
        }
    }

    // Only a change between the start screen and a workspace moves the window; after that its size is the
    // author's.
    private void FitScreen(EditorViewModel editor)
    {
        var start = editor.Workspace is null;
        if (start == _showsStart)
        {
            return;
        }

        _showsStart = start;
        WindowState = WindowState.Normal;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var size = start ? StartSize : WorkspaceSize;
        var room = screen is null ? size : screen.WorkingArea.Size.ToSize(screen.Scaling);
        if (start)
        {
            MinWidth = MinHeight = 0;
        }
        else
        {
            CanResize = true;
            CanMaximize = true;
            size = new Size(Math.Min(size.Width, room.Width), Math.Min(size.Height, room.Height));
        }

        Width = size.Width;
        Height = size.Height;
        if (start)
        {
            CanMaximize = false;
            CanResize = false;
        }
        else
        {
            MinWidth = MinWorkspaceSize.Width;
            MinHeight = MinWorkspaceSize.Height;
        }

        if (IsVisible && screen is not null)
        {
            var pixels = PixelSize.FromSize(size, screen.Scaling);
            Position = screen.WorkingArea.CenterRect(new PixelRect(pixels)).Position;
        }
    }

    private void OnUndoKeys(object? sender, KeyEventArgs e)
    {
        // A dialog owns the keyboard: nothing behind it saves, plays or undoes.
        if (DataContext is EditorViewModel { DialogHost.IsOpen: true })
        {
            e.Handled =
                e.Key == Key.F5
                || (e.Key == Key.S && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0);
            return;
        }

        if (e.Key == Key.F5 && DataContext is EditorViewModel { Workspace.Playing.PlayCommand: var play })
        {
            if (play.CanExecute(null))
            {
                play.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (
            DataContext is not EditorViewModel { Workspace: { } shell }
            || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0
        )
        {
            return;
        }

        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        System.Windows.Input.ICommand? command = e.Key switch
        {
            Key.Z when !shift => shell.UndoCommand,
            Key.Z or Key.Y => shell.RedoCommand,
            // Event text boxes write on focus loss, so the save keys leave the box first too.
            Key.S when !shift => shell.Projects.SaveCommand,
            _ => null,
        };
        if (command is null)
        {
            return;
        }

        // A field keeps typed text until it loses focus. Commit it first, so undo takes back what was just
        // typed instead of an older change that the field then writes over.
        if (FocusManager?.GetFocusedElement() is TextBox)
        {
            FocusManager.Focus(null);
        }

        if (command.CanExecute(null))
        {
            command.Execute(null);
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || DataContext is not EditorViewModel { Workspace: { } shell } editor)
        {
            return;
        }

        // A field keeps typed text until it loses focus, and it counts as a change to ask about.
        if (FocusManager?.GetFocusedElement() is TextBox)
        {
            FocusManager.Focus(null);
        }

        if (_closeConfirmed || !shell.Checking.IsDirty)
        {
            shell.Assistant.StopAssistant();
            shell.Playing.StopPlayback();
            return;
        }

        e.Cancel = true;
        if (_asking)
        {
            return;
        }

        _asking = true;
        var close = await editor.ConfirmCloseAsync();
        _asking = false;
        if (close)
        {
            shell.Assistant.StopAssistant();
            shell.Playing.StopPlayback();
            _closeConfirmed = true;
            Close();
        }
    }
}
