namespace CryBits.Editor.Play;

/// <summary>Starts, logs and stops the server and client the Play button owns.</summary>
public interface IEditorPlayService : IDisposable
{
    /// <summary>Whether a game session is running or starting.</summary>
    bool IsActive { get; }

    /// <summary>The current session status line.</summary>
    string Status { get; }

    /// <summary>The captured output and problems, oldest first.</summary>
    IReadOnlyList<string> OutputLines { get; }

    /// <summary>Raised when the status or output changed.</summary>
    event EventHandler? Changed;

    /// <summary>Saves, builds and starts the game, replacing any running session.</summary>
    /// <param name="request">What to play.</param>
    /// <param name="ct">Cancels the start.</param>
    /// <returns>The outcome.</returns>
    Task<EditorPlayOutcome> StartAsync(EditorPlayRequest request, CancellationToken ct = default);

    /// <summary>Stops every process the current session started.</summary>
    void Stop();
}
