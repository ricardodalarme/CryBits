using CryBits.Editor.Services.Play;

namespace CryBits.Editor.ViewModels;

public sealed partial class ShellViewModel
{
    /// <summary>The command that saves, builds and starts the game.</summary>
    public AsyncRelayCommand PlayCommand { get; private set; } = null!;

    /// <summary>The command that stops the game and server the Play button started.</summary>
    public RelayCommand StopPlayCommand { get; private set; } = null!;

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
        var session = _session;
        var folder = _folder;
        if (session is null || folder is null)
        {
            StatusMessage = "Open a project before playing.";
            return;
        }

        if (IsPlayStarting || _play.IsActive)
        {
            return;
        }

        IsPlayStarting = true;
        RefreshPlayState();
        try
        {
            string? mapName = null;
            if (MapModule.Draft.Map is { } map)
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
                        MapModule.Draft.Map?.Definition.Id,
                        mapName
                    ),
                    ct
                )
                .ConfigureAwait(true);
            StatusMessage = outcome.Message;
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

    private void InitializePlayCommands()
    {
        PlayCommand = new AsyncRelayCommand(
            () => PlayAsync(),
            () => _folder is not null && _session is not null && !IsBusy && !IsPlayStarting && !_play.IsActive,
            Fault("Play")
        );
        StopPlayCommand = new RelayCommand(StopPlayback, () => IsPlaying || IsPlayStarting);
        RefreshPlayState();
    }

    private async Task<bool> SaveForPlayAsync(CancellationToken ct)
    {
        await SaveAsync(ct).ConfigureAwait(true);
        return _session is not null && !_session.HasChanges;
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
        IsPlaying = _play.IsActive;
        PlayStatus = _play.Status;
        PlayOutput = string.Join(Environment.NewLine, _play.OutputLines);
        PlayCommand.RaiseCanExecuteChanged();
        StopPlayCommand.RaiseCanExecuteChanged();
    }
}
