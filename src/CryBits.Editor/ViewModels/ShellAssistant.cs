using CryBits.Editor.Agent;
using CryBits.Editor.Services;
using CryBits.Editor.Views;

namespace CryBits.Editor.ViewModels;

/// <summary>The AI assistant connection of the open editor window.</summary>
public sealed class ShellAssistant : ViewModelBase, IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly IEditorDialogs _dialogs;
    private ShellWindow? _window;
    private EditorLiveAgentBridge? _bridge;
    private IDisposable? _undoGroup;
    private string _client = "AI assistant";

    internal ShellAssistant(ShellViewModel shell, IEditorDialogs dialogs)
    {
        _shell = shell;
        _dialogs = dialogs;
        ToggleAssistantCommand = new RelayCommand(ToggleAssistant, () => _shell.IsWorkspaceOpen && _window is not null);
        StopAssistantCommand = new RelayCommand(StopAssistant, () => IsAssistantListening || IsAssistantConnected);
    }

    /// <summary>Enables or disables listening for an AI assistant on the open project.</summary>
    public RelayCommand ToggleAssistantCommand { get; }

    /// <summary>Stops the active AI assistant connection and ends its undo group.</summary>
    public RelayCommand StopAssistantCommand { get; }

    /// <summary>Whether the open editor is waiting for or serving an AI assistant.</summary>
    public bool IsAssistantListening
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsAssistantBannerVisible));
                OnPropertyChanged(nameof(AssistantButtonText));
                RaiseStates();
            }
        }
    }

    /// <summary>Whether an AI assistant is currently connected to this editor window.</summary>
    public bool IsAssistantConnected
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsAssistantBannerVisible));
                RaiseStates();
            }
        }
    }

    /// <summary>Whether the assistant activity bar should be shown.</summary>
    public bool IsAssistantBannerVisible => IsAssistantListening || IsAssistantConnected;

    /// <summary>The label on the toolbar assistant button.</summary>
    public string AssistantButtonText => IsAssistantListening ? "Assistant: On" : "Assistant";

    /// <summary>What the connected AI assistant is currently doing.</summary>
    public string AssistantActivity
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Records the shell window hosting this view model so the Assistant button can start the bridge.</summary>
    /// <param name="window">The hosting window.</param>
    public void AttachWindow(ShellWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
    }

    /// <summary>Starts listening for a local AI assistant on the open project.</summary>
    /// <param name="window">The shell window to drive, or <see langword="null"/> to use the attached window.</param>
    /// <param name="headless">Whether the window runs on the Avalonia headless platform (tests).</param>
    /// <returns>The running bridge.</returns>
    public EditorLiveAgentBridge Enable(ShellWindow? window = null, bool headless = false)
    {
        ObjectDisposedException.ThrowIf(_shell.IsDisposed, _shell);
        var host = window ?? _window ?? throw new InvalidOperationException("No editor window is attached.");
        var project = _shell.ProjectPath
            ?? throw new InvalidOperationException("Open a project before allowing an AI assistant.");

        StopAssistant();
        _bridge = new EditorLiveAgentBridge(host, _shell, project, headless);
        IsAssistantListening = true;
        AssistantActivity = "Assistant ready. Waiting for connection (you will be asked to confirm).";
        _shell.StatusMessage = "Assistant access enabled for this project.";
        return _bridge;
    }

    /// <summary>Stops the connected AI assistant and disables incoming assistant connections.</summary>
    public void StopAssistant()
    {
        var wasActive = IsAssistantConnected || IsAssistantListening;
        EndUndoGroup();

        var bridge = _bridge;
        _bridge = null;
        bridge?.Dispose();

        IsAssistantConnected = false;
        IsAssistantListening = false;
        AssistantActivity = string.Empty;
        if (wasActive)
        {
            _shell.StatusMessage = "AI assistant stopped.";
        }
    }

    /// <summary>Asks the user to approve an incoming AI assistant connection.</summary>
    internal Task<bool> RequestConsentAsync(string clientName, CancellationToken ct)
    {
        var projectName = _shell.ProjectPath is { Length: > 0 } path ? Path.GetFileName(path) : "this project";
        return _dialogs.ConfirmAsync(
            "Connect AI assistant",
            $"{clientName} wants to connect to the open editor for '{projectName}'. Allow it to view and edit this project beside you?",
            ct
        );
    }

    /// <summary>Marks the assistant as connected and opens its grouped undo scope.</summary>
    internal void OnConnected(string clientName)
    {
        _client = clientName;
        IsAssistantConnected = true;
        BeginUndoGroup("Connected");
        _shell.StatusMessage =
            $"{clientName} connected. Press Undo once to revert its changes, or click Stop assistant.";
    }

    /// <summary>Marks the assistant as disconnected and closes its grouped undo scope.</summary>
    internal void OnDisconnected()
    {
        EndUndoGroup();
        IsAssistantConnected = false;
        if (IsAssistantListening)
        {
            AssistantActivity = "Assistant disconnected. Waiting for connection.";
        }
        else
        {
            AssistantActivity = string.Empty;
        }
    }

    /// <summary>Updates what the activity banner shows for the assistant.</summary>
    internal void SetActivity(string activity)
    {
        if (_undoGroup is null && _shell.Session is not null)
        {
            _undoGroup = _shell.Session.BeginUndoGroup();
        }

        AssistantActivity = $"{_client}: {activity}";
        _shell.StatusMessage = AssistantActivity;
    }

    /// <summary>Starts a fresh single-step undo group for the assistant's upcoming edits.</summary>
    internal void BeginUndoGroup(string? label = null)
    {
        EndUndoGroup();
        if (_shell.Session is not null)
        {
            _undoGroup = _shell.Session.BeginUndoGroup();
        }

        AssistantActivity = string.IsNullOrWhiteSpace(label) ? $"{_client}: working" : $"{_client}: {label}";
    }

    /// <summary>Closes the assistant's current undo group.</summary>
    internal void EndUndoGroup()
    {
        var group = _undoGroup;
        _undoGroup = null;
        group?.Dispose();
    }

    internal void RaiseStates()
    {
        ToggleAssistantCommand.RaiseCanExecuteChanged();
        StopAssistantCommand.RaiseCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose() => StopAssistant();

    private void ToggleAssistant()
    {
        if (IsAssistantListening || IsAssistantConnected)
        {
            StopAssistant();
        }
        else
        {
            Enable();
        }
    }
}
