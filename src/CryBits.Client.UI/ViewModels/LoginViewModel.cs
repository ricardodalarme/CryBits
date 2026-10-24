using CryBits.Client.UI.Ports;

namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// The login screen: credential validation, a busy state, and a single player-safe error.
/// </summary>
/// <remarks>
/// <para>
/// <b>No password retention.</b> The password exists only in <see cref="Password"/> while the player is
/// typing and is cleared as soon as the submit completes, whether it succeeded, failed, or was cancelled.
/// It is never written to <see cref="ScreenViewModel.ErrorMessage"/>, a toast, a log, or a command result.
/// </para>
/// <para>
/// Validation runs before the command reaches the session, so an empty or malformed field costs no round
/// trip and produces the same message the tests assert.
/// </para>
/// </remarks>
public sealed class LoginViewModel : ScreenViewModel
{
    private readonly IClientSessionCommands _commands;
    private readonly IScreenNavigator _navigator;
    private string _username = string.Empty;
    private string _password = string.Empty;

    /// <summary>Creates the login screen.</summary>
    /// <param name="commands">The session port.</param>
    /// <param name="navigator">The navigator to use after a successful login.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public LoginViewModel(IClientSessionCommands commands, IScreenNavigator navigator)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(navigator);

        _commands = commands;
        _navigator = navigator;
        SubmitCommand = new AsyncRelayCommand(SubmitAsync, () => CanSubmit, ShowUnexpected);
    }

    /// <summary>The account name being typed.</summary>
    public string Username
    {
        get => _username;
        set
        {
            if (SetProperty(ref _username, value ?? string.Empty))
            {
                RefreshCanSubmit();
            }
        }
    }

    /// <summary>The password being typed.</summary>
    /// <remarks>
    /// The property is the only place the password is held. Do not bind it into a message or a log.
    /// </remarks>
    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value ?? string.Empty))
            {
                RefreshCanSubmit();
            }
        }
    }

    /// <summary>Returns whether the submit button is enabled.</summary>
    public bool CanSubmit =>
        IsNotBusy && Username.Length > 0 && Password.Length > 0;

    /// <summary>The submit command.</summary>
    public AsyncRelayCommand SubmitCommand { get; }

    /// <summary>Clears the password field and its backing value.</summary>
    public void ClearPassword()
    {
        if (_password.Length != 0)
        {
            Password = string.Empty;
        }
    }

    private async Task SubmitAsync()
    {
        string username = Username.Trim();
        string? validation = AccountRules.ValidateUsername(username) ?? AccountRules.ValidatePassword(Password);
        if (validation is not null)
        {
            ShowError(validation);
            ClearPassword();
            return;
        }

        IsBusy = true;
        ClearError();
        RefreshCanSubmit();

        try
        {
            ClientCommandResult result = await _commands
                .LoginAsync(username, Password, CancellationToken.None)
                .ConfigureAwait(true);

            if (!result.Succeeded)
            {
                ShowError(result.Error ?? UiStrings.UnexpectedFailure);
                return;
            }

            await _navigator.ShowCharacterSelectAsync().ConfigureAwait(true);
        }
        finally
        {
            ClearPassword();
            IsBusy = false;
            RefreshCanSubmit();
        }
    }

    private void RefreshCanSubmit()
    {
        OnPropertyChanged(nameof(CanSubmit));
        SubmitCommand.RaiseCanExecuteChanged();
    }
}
