namespace CryBits.Client.Login;

/// <summary>What the login flow asks of the host that owns its screen and the game's text.</summary>
public interface ILoginFlowHost
{
    /// <summary>The translated text for a key, or the fallback when the game has none.</summary>
    string Local(string key, string fallback);

    /// <summary>The translated text for a key with arguments, or the fallback when the game has none.</summary>
    string Format(string key, string fallback, params object[] arguments);

    /// <summary>A friendlier text for a known failure, or the failure itself.</summary>
    string Friendly(string error);

    /// <summary>Starts a fresh game, throwing away the previous character's state.</summary>
    void NewGame();

    /// <summary>Shows one stage.</summary>
    void Navigate(LoginStage stage);

    /// <summary>Marks the interface for a refresh.</summary>
    void Changed();

    /// <summary>Schedules async work on the game thread.</summary>
    void Run(Func<Task> work);

    /// <summary>Whether the game session is still active.</summary>
    bool IsSessionActive { get; }

    /// <summary>Whether the server reported an internal error.</summary>
    bool ServerFailed { get; }

    /// <summary>Disconnects the game session.</summary>
    Task DisconnectAsync();
}
