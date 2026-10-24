namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// The player-facing UI chrome text.
/// </summary>
/// <remarks>
/// Screen chrome (validation messages, button labels outside a HUD) lives here as one data-like surface,
/// so a test can assert exact messages and a later localization pass has one place to replace. Gameplay
/// text and HUD labels come from the content localization set instead.
/// </remarks>
public static class UiStrings
{
    /// <summary>The username field is empty.</summary>
    public const string UsernameRequired = "Enter your account name.";

    /// <summary>The username is too short.</summary>
    public const string UsernameTooShort = "The account name must be at least 3 characters.";

    /// <summary>The username is too long.</summary>
    public const string UsernameTooLong = "The account name must be at most 32 characters.";

    /// <summary>The username contains a character the server does not accept.</summary>
    public const string UsernameInvalid = "The account name may only contain letters, digits, and underscores.";

    /// <summary>The password field is empty.</summary>
    public const string PasswordRequired = "Enter your password.";

    /// <summary>The password is too short.</summary>
    public const string PasswordTooShort = "The password must be at least 6 characters.";

    /// <summary>The password is too long.</summary>
    public const string PasswordTooLong = "The password must be at most 128 characters.";

    /// <summary>The character name is empty.</summary>
    public const string CharacterNameRequired = "Enter a character name.";

    /// <summary>The character name is too short.</summary>
    public const string CharacterNameTooShort = "The character name must be at least 3 characters.";

    /// <summary>The character name is too long.</summary>
    public const string CharacterNameTooLong = "The character name must be at most 20 characters.";

    /// <summary>The character name contains a character the server does not accept.</summary>
    public const string CharacterNameInvalid = "The character name may only contain letters and digits.";

    /// <summary>The character name starts with a digit.</summary>
    public const string CharacterNameMustStartWithLetter = "The character name must start with a letter.";

    /// <summary>No character is selected.</summary>
    public const string CharacterRequired = "Select a character.";

    /// <summary>The account has no characters yet.</summary>
    public const string NoCharacters = "No characters yet. Create one to enter the world.";

    /// <summary>The delete confirmation prompt.</summary>
    public const string DeleteConfirmation = "Delete this character permanently?";

    /// <summary>An unexpected screen failure.</summary>
    public const string UnexpectedFailure = "Something went wrong. Try again.";

    /// <summary>The chat message is empty.</summary>
    public const string ChatMessageRequired = "Type a message before sending.";

    /// <summary>The connection was lost.</summary>
    public const string ConnectionLost = "The connection to the server was lost.";

    /// <summary>The client is reconnecting.</summary>
    public const string Reconnecting = "Reconnecting…";

    /// <summary>The client reconnected.</summary>
    public const string Reconnected = "Reconnected.";

    /// <summary>The shop is not available in this session.</summary>
    public const string ShopUnavailable = "The shop is not available in this session.";

    /// <summary>The trade is not available in this session.</summary>
    public const string TradeUnavailable = "The trade is not available in this session.";

    /// <summary>The party is not available in this session.</summary>
    public const string PartyUnavailable = "The party is not available in this session.";

    /// <summary>The player is dead.</summary>
    public const string YouDied = "You died.";

    /// <summary>The settings were applied for this session.</summary>
    public const string SettingsApplied = "Settings applied.";

    /// <summary>The inventory is empty.</summary>
    public const string InventoryEmpty = "Your inventory is empty.";

    /// <summary>The server sent a keyframe; per-entity UI state was rebuilt.</summary>
    public const string ReplicaRebuilt = "World state refreshed.";

    /// <summary>Formats a damage notification.</summary>
    /// <param name="amount">The damage amount.</param>
    /// <param name="critical">Whether the hit was critical.</param>
    /// <returns>The message.</returns>
    public static string Damage(int amount, bool critical) =>
        critical
            ? FormattableString.Invariant($"Critical hit: {amount} damage.")
            : FormattableString.Invariant($"Hit: {amount} damage.");

    /// <summary>Formats a level-up notification.</summary>
    /// <param name="level">The new level.</param>
    /// <returns>The message.</returns>
    public static string LevelUp(int level) =>
        FormattableString.Invariant($"Level up: you are now level {level}.");

    /// <summary>Formats a rejected-command notification.</summary>
    /// <param name="reason">The reason code name.</param>
    /// <returns>The message.</returns>
    public static string CommandRejected(string reason) =>
        FormattableString.Invariant($"The server rejected the action ({reason}).");

    /// <summary>Formats a shop notification.</summary>
    /// <param name="amount">The number of items.</param>
    /// <param name="price">The total price.</param>
    /// <returns>The message.</returns>
    public static string ShopTransaction(int amount, int price) =>
        FormattableString.Invariant($"Purchase complete: {amount} item(s) for {price} gold.");

    /// <summary>Formats a party notification.</summary>
    /// <param name="change">The change name.</param>
    /// <returns>The message.</returns>
    public static string PartyChange(string change) => FormattableString.Invariant($"Party: {change}.");

    /// <summary>Formats a trade notification.</summary>
    /// <returns>The message.</returns>
    public static string TradeCompleted() => "Trade complete.";
}

/// <summary>
/// The severity of a toast.
/// </summary>
public enum ToastSeverity : byte
{
    /// <summary>Neutral information.</summary>
    Info = 0,

    /// <summary>A successful action.</summary>
    Success = 1,

    /// <summary>A non-blocking warning.</summary>
    Warning = 2,

    /// <summary>A failure the player should notice.</summary>
    Error = 3,
}

/// <summary>
/// One transient notification shown by the game screen.
/// </summary>
/// <param name="Message">The player-safe message.</param>
/// <param name="Severity">How the toast is styled.</param>
/// <param name="CreatedFrame">The pump frame the toast was added on; used for bounded lifetimes.</param>
public sealed record ToastViewModel(string Message, ToastSeverity Severity, long CreatedFrame = 0)
{
    /// <summary>Returns whether the toast reports a failure.</summary>
    public bool IsError => Severity == ToastSeverity.Error;
}
