namespace CryBits.Editor.Ui.Dialogs;

/// <summary>The two most common questions.</summary>
public static class DialogExtensions
{
    /// <summary>Shows a blocking error and completes when the author closes it.</summary>
    public static Task ShowBlockingErrorAsync(
        this IEditorDialogs dialogs,
        string title,
        string message,
        CancellationToken ct = default
    ) => dialogs.ShowAsync(MessageDialog.Error(title, message), ct);

    /// <summary>Asks the author to confirm an operation.</summary>
    public static Task<bool> ConfirmAsync(
        this IEditorDialogs dialogs,
        string title,
        string message,
        CancellationToken ct = default
    ) =>
        dialogs.ShowAsync(
            new MessageDialog
            {
                Title = title,
                Message = message,
                PrimaryText = "Continue",
            },
            ct
        );
}
