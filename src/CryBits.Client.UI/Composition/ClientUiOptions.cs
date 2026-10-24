namespace CryBits.Client.UI.Composition;

/// <summary>
/// Configuration the client host supplies to the user interface.
/// </summary>
/// <remarks>
/// The options are data only: they never contain credentials, a password, or a live session. Login
/// credentials live in the login view model for the duration of one submit and are cleared afterwards.
/// </remarks>
public sealed record ClientUiOptions
{
    /// <summary>The name shown in the shell title bar.</summary>
    public string ApplicationName { get; init; } = "CryBits";

    /// <summary>The characters per second used to pace chat and toast scrolling; zero disables pacing.</summary>
    public int TextScrollCharactersPerSecond { get; init; } = 60;

    /// <summary>The maximum number of chat lines retained by the game screen.</summary>
    public int ChatHistoryLimit { get; init; } = 128;

    /// <summary>The interval, in milliseconds, between typing notification checks.</summary>
    public int TypingNotificationIntervalMilliseconds { get; init; } = 500;
}
