using CryBits.Editor.Services;

namespace CryBits.Editor.Panels.Agent;

/// <summary>
/// Non-blocking dialogs for the headless editor: errors are kept for the command reply, and every
/// question is answered "no" unless the command said <c>confirm</c>.
/// </summary>
public sealed class EditorAgentDialogs : IEditorDialogs
{
    /// <summary>The newest blocking error, or <see langword="null"/>.</summary>
    public string? LastError { get; private set; }

    /// <summary>Whether the next question is answered "yes". One answer only.</summary>
    public bool ConfirmNext { get; set; }

    /// <summary>The newest question answered "no", or <see langword="null"/>.</summary>
    public string? Refused { get; private set; }

    /// <summary>Clears what was remembered before an operation.</summary>
    public void Clear()
    {
        LastError = null;
        Refused = null;
        ConfirmNext = false;
    }

    /// <inheritdoc />
    public Task ShowBlockingErrorAsync(string title, string message, CancellationToken ct = default)
    {
        LastError = $"{title}: {message}";
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct = default)
    {
        if (ConfirmNext)
        {
            ConfirmNext = false;
            return Task.FromResult(true);
        }

        Refused = $"{title}: {message}";
        return Task.FromResult(false);
    }

    /// <inheritdoc />
    public Task<string?> PickFolderAsync(string title, CancellationToken ct = default) =>
        Task.FromResult<string?>(null);
}
