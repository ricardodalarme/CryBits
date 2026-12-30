using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nox.Avalonia;

namespace CryBits.Editor.Ui.Dialogs.Views;

/// <summary>Shows the dialog on top over the window and keeps the keyboard in it.</summary>
public sealed partial class DialogHost : UserControl
{
    private readonly Dialog _dialog;
    private IInputElement? _previousFocus;

    /// <summary>Creates the host.</summary>
    public DialogHost()
    {
        AvaloniaXamlLoader.Load(this);
        _dialog = this.FindControl<Dialog>("Dialog")!;
        _dialog.Closed += (_, button) => (_dialog.DataContext as EditorDialog)?.Choose(button);
        _dialog.DataContextChanged += (_, _) => OnDialogChanged();
    }

    private void OnDialogChanged()
    {
        var focus = TopLevel.GetTopLevel(this)?.FocusManager;
        if (_dialog.DataContext is not EditorDialog dialog)
        {
            (_previousFocus as InputElement)?.Focus();
            _previousFocus = null;
            return;
        }

        _previousFocus ??= focus?.GetFocusedElement();
        // After the content has its template.
        Dispatcher.UIThread.Post(() => FocusFirst(dialog), DispatcherPriority.Loaded);
    }

    // A text box first; without one the safe button, so a destructive question starts on Cancel.
    private void FocusFirst(EditorDialog dialog)
    {
        var buttons = dialog.Kind == DialogKind.Confirm ? "PART_PrimaryButton" : "PART_SecondaryButton";
        var target = _dialog
            .GetVisualDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(static box => box.IsEffectivelyVisible)
            ?? (Control?)
                _dialog.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Name == buttons);
        target?.Focus(NavigationMethod.Tab);
    }
}
