using CryBits.Editor.Agent;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Views;

namespace CryBits.Editor.ViewModels;

public sealed partial class ShellViewModel
{
    private ShellWindow? _window;
    private EditorLiveAgentBridge? _assistantBridge;
    private IDisposable? _assistantUndoGroup;
    private bool _isAssistantListening;
    private bool _isAssistantConnected;
    private string _assistantActivity = string.Empty;
    private string _assistantClient = "AI assistant";

    /// <summary>Enables or disables listening for an AI assistant on the open project.</summary>
    public RelayCommand ToggleAssistantCommand { get; private set; } = null!;

    /// <summary>Stops the active AI assistant connection and ends its undo group.</summary>
    public RelayCommand StopAssistantCommand { get; private set; } = null!;

    /// <summary>Whether the open editor is waiting for or serving an AI assistant.</summary>
    public bool IsAssistantListening
    {
        get => _isAssistantListening;
        private set
        {
            if (SetProperty(ref _isAssistantListening, value))
            {
                OnPropertyChanged(nameof(IsAssistantBannerVisible));
                OnPropertyChanged(nameof(AssistantButtonText));
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Whether an AI assistant is currently connected to this editor window.</summary>
    public bool IsAssistantConnected
    {
        get => _isAssistantConnected;
        private set
        {
            if (SetProperty(ref _isAssistantConnected, value))
            {
                OnPropertyChanged(nameof(IsAssistantBannerVisible));
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Whether the assistant activity bar should be shown.</summary>
    public bool IsAssistantBannerVisible => _isAssistantListening || _isAssistantConnected;

    /// <summary>The label on the toolbar assistant button.</summary>
    public string AssistantButtonText => _isAssistantListening ? "Assistant: On" : "Assistant";

    /// <summary>What the connected AI assistant is currently doing.</summary>
    public string AssistantActivity
    {
        get => _assistantActivity;
        private set => SetProperty(ref _assistantActivity, value);
    }

    /// <summary>The map editor module, used by editor agents.</summary>
    internal MapEditorViewModel MapModule => _mapModule;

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
    public EditorLiveAgentBridge EnableAssistant(ShellWindow? window = null, bool headless = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ShellWindow host = window ?? _window
            ?? throw new InvalidOperationException("No editor window is attached.");
        string project = ProjectPath
            ?? throw new InvalidOperationException("Open a project before allowing an AI assistant.");

        StopAssistant();
        _assistantBridge = new EditorLiveAgentBridge(host, this, project, headless);
        IsAssistantListening = true;
        AssistantActivity = "Assistant ready. Waiting for connection (you will be asked to confirm).";
        StatusMessage = "Assistant access enabled for this project.";
        return _assistantBridge;
    }

    /// <summary>Stops the connected AI assistant and disables incoming assistant connections.</summary>
    public void StopAssistant()
    {
        bool wasActive = _isAssistantConnected || _isAssistantListening;
        EndAssistantUndoGroup();

        EditorLiveAgentBridge? bridge = _assistantBridge;
        _assistantBridge = null;
        bridge?.Dispose();

        IsAssistantConnected = false;
        IsAssistantListening = false;
        AssistantActivity = string.Empty;
        if (wasActive)
        {
            StatusMessage = "AI assistant stopped.";
        }
    }

    /// <summary>Asks the user to approve an incoming AI assistant connection.</summary>
    internal Task<bool> RequestAssistantConsentAsync(string clientName, CancellationToken ct)
    {
        string projectName = ProjectPath is { Length: > 0 } path ? Path.GetFileName(path) : "this project";
        return _dialogs.ConfirmAsync(
            "Connect AI assistant",
            $"{clientName} wants to connect to the open editor for '{projectName}'. Allow it to view and edit this project beside you?",
            ct);
    }

    /// <summary>Marks the assistant as connected and opens its grouped undo scope.</summary>
    internal void OnAssistantConnected(string clientName)
    {
        _assistantClient = clientName;
        IsAssistantConnected = true;
        BeginAssistantUndoGroup("Connected");
        StatusMessage = $"{clientName} connected. Press Undo once to revert its changes, or click Stop assistant.";
    }

    /// <summary>Marks the assistant as disconnected and closes its grouped undo scope.</summary>
    internal void OnAssistantDisconnected()
    {
        EndAssistantUndoGroup();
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
    internal void SetAssistantActivity(string activity)
    {
        if (_assistantUndoGroup is null && _session is not null)
        {
            _assistantUndoGroup = _session.BeginUndoGroup();
        }

        AssistantActivity = $"{_assistantClient}: {activity}";
        StatusMessage = AssistantActivity;
    }

    /// <summary>Starts a fresh single-step undo group for the assistant's upcoming edits.</summary>
    internal void BeginAssistantUndoGroup(string? label = null)
    {
        EndAssistantUndoGroup();
        if (_session is not null)
        {
            _assistantUndoGroup = _session.BeginUndoGroup();
        }

        AssistantActivity = string.IsNullOrWhiteSpace(label)
            ? $"{_assistantClient}: working"
            : $"{_assistantClient}: {label}";
    }

    /// <summary>Closes the assistant's current undo group.</summary>
    internal void EndAssistantUndoGroup()
    {
        IDisposable? group = _assistantUndoGroup;
        _assistantUndoGroup = null;
        group?.Dispose();
    }

    private void InitializeAssistantCommands()
    {
        ToggleAssistantCommand = new RelayCommand(
            ToggleAssistant,
            () => IsWorkspaceOpen && _window is not null);
        StopAssistantCommand = new RelayCommand(
            StopAssistant,
            () => IsAssistantListening || IsAssistantConnected);
    }

    private void ToggleAssistant()
    {
        if (IsAssistantListening || IsAssistantConnected)
        {
            StopAssistant();
        }
        else
        {
            EnableAssistant();
        }
    }
}
