namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// Base class for the top-level screens: busy state and one player-safe error.
/// </summary>
/// <remarks>
/// The screens share the same failure surface so a headless test can drive any of them through the same
/// contract: a command sets <see cref="IsBusy"/>, then either clears the error or sets a message a view
/// renders. No screen exposes an exception to the visual tree.
/// </remarks>
public abstract class ScreenViewModel : ViewModelBase
{
    private bool _isBusy;
    private string? _errorMessage;

    /// <summary>Returns whether an operation is running.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        protected set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
            }
        }
    }

    /// <summary>Returns whether no operation is running, for bindings that need a positive flag.</summary>
    public bool IsNotBusy => !_isBusy;

    /// <summary>The current player-safe error, or <see langword="null"/>.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        protected set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    /// <summary>Returns whether <see cref="ErrorMessage"/> carries text.</summary>
    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    /// <summary>Clears the current error.</summary>
    protected void ClearError() => ErrorMessage = null;

    /// <summary>Shows a player-safe error.</summary>
    /// <param name="message">The message.</param>
    protected void ShowError(string message) => ErrorMessage = message;

    /// <summary>Shows the unexpected-failure message for an exception.</summary>
    /// <param name="exception">The exception to report; it is never shown to the player.</param>
    protected void ShowUnexpected(Exception exception)
    {
        _ = exception;
        ErrorMessage = UiStrings.UnexpectedFailure;
    }
}
