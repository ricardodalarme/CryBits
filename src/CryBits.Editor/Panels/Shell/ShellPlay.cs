using CryBits.Editor.Play;
using CryBits.Editor.Workspace;
using CryBits.Processes;

namespace CryBits.Editor.Panels.Shell;

/// <summary>Playing the open project: save, build, start the server and client, and stop them.</summary>
public sealed class ShellPlay : ViewModelBase, IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly IEditorPlayService _play;
    private readonly SynchronizationContext? _uiContext;
    private bool _disposed;

    internal ShellPlay(ShellViewModel shell, EditorShellOptions options, IEditorPlayService? play)
    {
        _shell = shell;
        _play = play
            ?? new EditorPlayService(
                options.Play ?? new EditorPlayOptions(),
                new SystemProcessRunner(),
                new EditorPlayGameBuilder()
            );
        _uiContext = SynchronizationContext.Current;
        _play.Changed += OnPlayChanged;
        PlayCommand = new AsyncRelayCommand(
            () => PlayAsync(),
            () =>
                _shell.Projects.Folder is not null
                && _shell.Session is not null
                && !_shell.IsBusy
                && !IsPlayStarting
                && !_play.IsActive,
            _shell.Fault("Play")
        );
        StopPlayCommand = new RelayCommand(StopPlayback, () => IsPlaying || IsPlayStarting);
        RefreshPlayState();
    }

    /// <summary>The command that saves, builds and starts the game.</summary>
    public AsyncRelayCommand PlayCommand { get; }

    /// <summary>The command that stops the game and server the Play button started.</summary>
    public RelayCommand StopPlayCommand { get; }

    /// <summary>Whether a Play session is running.</summary>
    public bool IsPlaying
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The Play status line.</summary>
    public string PlayStatus
    {
        get;
        private set => SetProperty(ref field, value);
    } = "Not playing";

    /// <summary>The captured server, client and problem output of Play.</summary>
    public string PlayOutput
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    private bool IsPlayStarting
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Saves the open project, builds a game folder, starts its server and client and creates the test
    /// character on the map the author is editing.
    /// </summary>
    /// <param name="ct">Cancels the start.</param>
    /// <returns>A task that completes when the game is running or the start failed.</returns>
    public async Task PlayAsync(CancellationToken ct = default)
    {
        var session = _shell.Session;
        var folder = _shell.Projects.Folder;
        if (session is null || folder is null)
        {
            _shell.StatusMessage = "Open a project before playing.";
            return;
        }

        if (IsPlayStarting || _play.IsActive)
        {
            return;
        }

        IsPlayStarting = true;
        _shell.BottomTab = 1;
        _shell.IsBottomPanelOpen = true;
        RefreshPlayState();
        try
        {
            string? mapName = null;
            if (_shell.MapModule.Draft.Map is { } map)
            {
                mapName =
                    session.TryGetDraftSnapshot(out var draft)
                    && draft.Localization.TryGet(map.Definition.Name, out var text)
                        ? text
                        : map.Definition.Name.Value;
            }

            var outcome = await _play
                .StartAsync(
                    new EditorPlayRequest(
                        folder.Folder.Path,
                        SaveForPlayAsync,
                        _shell.MapModule.Draft.Map?.Definition.Id,
                        mapName
                    ),
                    ct
                )
                .ConfigureAwait(true);
            _shell.StatusMessage = outcome.Message;
        }
        finally
        {
            IsPlayStarting = false;
            RefreshPlayState();
        }
    }

    /// <summary>Stops the game and server the Play button started.</summary>
    public void StopPlayback()
    {
        _play.Stop();
        RefreshPlayState();
    }

    internal void RaiseStates()
    {
        PlayCommand.RaiseCanExecuteChanged();
        StopPlayCommand.RaiseCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _play.Changed -= OnPlayChanged;
        _play.Dispose();
    }

    private async Task<bool> SaveForPlayAsync(CancellationToken ct)
    {
        await _shell.Projects.SaveAsync(ct).ConfigureAwait(true);
        return _shell.Session is not null && !_shell.Session.HasChanges;
    }

    private void OnPlayChanged(object? sender, EventArgs e)
    {
        if (_uiContext is not null && !ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            _uiContext.Post(_ => RefreshPlayState(), null);
            return;
        }

        RefreshPlayState();
    }

    private void RefreshPlayState()
    {
        var wasPlaying = IsPlaying;
        IsPlaying = _play.IsActive;
        PlayStatus = _play.Status;
        // "Playing. Press Stop to end." must not stay once it has ended, by Stop or by closing the game.
        if (wasPlaying && !IsPlaying)
        {
            _shell.StatusMessage = PlayStatus;
        }
        PlayOutput = string.Join(Environment.NewLine, _play.OutputLines);
        PlayCommand.RaiseCanExecuteChanged();
        StopPlayCommand.RaiseCanExecuteChanged();
    }
}
