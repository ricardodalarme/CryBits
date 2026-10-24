namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// Navigation between the top-level screens.
/// </summary>
/// <remarks>
/// The navigator is passed to each screen as a constructor dependency, so a screen can move the shell
/// forward without resolving anything from a container. The methods are asynchronous because entering a
/// screen may fetch its data; a screen awaits the call and keeps its busy state until it returns.
/// </remarks>
public interface IScreenNavigator
{
    /// <summary>Shows the login screen and discards the previous screen.</summary>
    /// <returns>A task that completes when the screen is current.</returns>
    Task ShowLoginAsync();

    /// <summary>Shows the character list for the authenticated account.</summary>
    /// <returns>A task that completes when the list has loaded or failed.</returns>
    Task ShowCharacterSelectAsync();

    /// <summary>Shows the game screen for the selected character.</summary>
    /// <returns>A task that completes when the screen is current.</returns>
    Task ShowGameAsync();
}

/// <summary>
/// Creates the screen view models for the shell.
/// </summary>
/// <remarks>
/// The factory is the only place that knows every screen's dependencies. It receives the navigator as a
/// parameter instead of holding it as a field, which keeps the shell/factory pair acyclic in the container
/// and makes the screens trivially constructible in a test.
/// </remarks>
public interface IScreenFactory
{
    /// <summary>Creates the login screen.</summary>
    /// <param name="navigator">The navigator the screen calls.</param>
    /// <returns>The screen view model.</returns>
    LoginViewModel CreateLogin(IScreenNavigator navigator);

    /// <summary>Creates the character list screen.</summary>
    /// <param name="navigator">The navigator the screen calls.</param>
    /// <returns>The screen view model.</returns>
    CharacterSelectViewModel CreateCharacterSelect(IScreenNavigator navigator);

    /// <summary>Creates the game screen.</summary>
    /// <param name="navigator">The navigator the screen calls.</param>
    /// <returns>The screen view model.</returns>
    GameViewModel CreateGame(IScreenNavigator navigator);
}

/// <summary>
/// The credential, account-name, and character-name rules the screens enforce before a command runs.
/// </summary>
/// <remarks>
/// The rules are pure and shared between the view models and the tests, so a screen cannot accept a name
/// the test suite rejects. The server re-validates everything; these checks exist to fail fast with a
/// precise message instead of a round trip.
/// </remarks>
public static class AccountRules
{
    /// <summary>The shortest accepted account name.</summary>
    public const int MinUsernameLength = 3;

    /// <summary>The longest accepted account name.</summary>
    public const int MaxUsernameLength = 32;

    /// <summary>The shortest accepted password.</summary>
    public const int MinPasswordLength = 6;

    /// <summary>The longest accepted password.</summary>
    public const int MaxPasswordLength = 128;

    /// <summary>The shortest accepted character name.</summary>
    public const int MinCharacterNameLength = 3;

    /// <summary>The longest accepted character name.</summary>
    public const int MaxCharacterNameLength = 20;

    /// <summary>Validates an account name.</summary>
    /// <param name="username">The proposed name.</param>
    /// <returns>The player-safe error, or <see langword="null"/> when the name is acceptable.</returns>
    public static string? ValidateUsername(string? username)
    {
        string value = username?.Trim() ?? string.Empty;

        if (value.Length == 0)
        {
            return UiStrings.UsernameRequired;
        }

        if (value.Length < MinUsernameLength)
        {
            return UiStrings.UsernameTooShort;
        }

        if (value.Length > MaxUsernameLength)
        {
            return UiStrings.UsernameTooLong;
        }

        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                return UiStrings.UsernameInvalid;
            }
        }

        return null;
    }

    /// <summary>Validates a password.</summary>
    /// <param name="password">The proposed password.</param>
    /// <returns>The player-safe error, or <see langword="null"/> when the password is acceptable.</returns>
    /// <remarks>The message never contains the password or any prefix of it.</remarks>
    public static string? ValidatePassword(string? password)
    {
        string value = password ?? string.Empty;

        if (value.Length == 0)
        {
            return UiStrings.PasswordRequired;
        }

        if (value.Length < MinPasswordLength)
        {
            return UiStrings.PasswordTooShort;
        }

        if (value.Length > MaxPasswordLength)
        {
            return UiStrings.PasswordTooLong;
        }

        return null;
    }

    /// <summary>Validates a character name.</summary>
    /// <param name="name">The proposed name.</param>
    /// <returns>The player-safe error, or <see langword="null"/> when the name is acceptable.</returns>
    public static string? ValidateCharacterName(string? name)
    {
        string value = name?.Trim() ?? string.Empty;

        if (value.Length == 0)
        {
            return UiStrings.CharacterNameRequired;
        }

        if (value.Length < MinCharacterNameLength)
        {
            return UiStrings.CharacterNameTooShort;
        }

        if (value.Length > MaxCharacterNameLength)
        {
            return UiStrings.CharacterNameTooLong;
        }

        if (!char.IsAsciiLetter(value[0]))
        {
            return UiStrings.CharacterNameMustStartWithLetter;
        }

        foreach (char character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                return UiStrings.CharacterNameInvalid;
            }
        }

        return null;
    }
}
