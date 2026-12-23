using CryBits.Editor.Services;

namespace CryBits.Editor.Agent;

/// <summary>Non-blocking dialogs for the headless editor: errors are kept for the command reply.</summary>
public sealed class EditorAgentDialogs : IEditorDialogs
{
    /// <summary>The newest blocking error, or <see langword="null"/>.</summary>
    public string? LastError { get; private set; }

    /// <summary>Clears the remembered error before an operation.</summary>
    public void Clear() => LastError = null;

    /// <inheritdoc />
    public Task ShowBlockingErrorAsync(string title, string message, CancellationToken ct = default)
    {
        LastError = $"{title}: {message}";
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct = default) =>
        Task.FromResult(true);

    /// <inheritdoc />
    public Task<string?> PickFolderAsync(string title, CancellationToken ct = default) =>
        Task.FromResult<string?>(null);
}
