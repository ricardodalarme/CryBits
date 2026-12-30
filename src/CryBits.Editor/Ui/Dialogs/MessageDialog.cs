using Nox.Avalonia;

namespace CryBits.Editor.Ui.Dialogs;

/// <summary>A yes or no question, or an error to read.</summary>
public sealed class MessageDialog : EditorDialog<bool>
{
    /// <summary>The message.</summary>
    public required string Message { get; init; }

    /// <inheritdoc />
    public override string Summary => $"{Title}: {Message}";

    /// <inheritdoc />
    public override bool Cancelled => false;

    /// <inheritdoc />
    public override bool Accepted => true;

    /// <summary>An error with a Close button.</summary>
    public static MessageDialog Error(string title, string message) =>
        new()
        {
            Title = title,
            Message = message,
            Kind = DialogKind.Error,
            SecondaryText = "Close",
        };
}
