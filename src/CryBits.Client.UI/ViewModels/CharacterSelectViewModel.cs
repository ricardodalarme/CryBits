using CryBits.Client.UI.Ports;
using System.Collections.ObjectModel;
using System.Globalization;

namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// One row of the character list.
/// </summary>
/// <remarks>
/// The row is derived from the session's <see cref="CharacterSummary"/> and holds no command: the screen
/// owns the commands, so a delete always goes through the confirmation state even when the row is
/// re-created by a refresh.
/// </remarks>
public sealed class CharacterListItemViewModel
{
    /// <summary>Creates a row from a summary.</summary>
    /// <param name="summary">The character summary.</param>
    /// <exception cref="ArgumentNullException"><paramref name="summary"/> is <see langword="null"/>.</exception>
    public CharacterListItemViewModel(CharacterSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        Id = summary.Id;
        Name = summary.Name;
        Level = summary.Level;
        ClassName = summary.ClassName;
    }

    /// <summary>The stable character identity.</summary>
    public string Id { get; }

    /// <summary>The character name.</summary>
    public string Name { get; }

    /// <summary>The character level.</summary>
    public int Level { get; }

    /// <summary>The class display name, or empty when the content is not loaded.</summary>
    public string ClassName { get; }

    /// <summary>The compact description shown under the name.</summary>
    public string Description => string.IsNullOrEmpty(ClassName)
        ? FormattableString.Invariant($"Level {Level.ToString(CultureInfo.InvariantCulture)}")
        : FormattableString.Invariant($"Level {Level.ToString(CultureInfo.InvariantCulture)} · {ClassName}");
}

/// <summary>
/// The character select screen: list, create, delete with confirmation, and enter the world.
/// </summary>
/// <remarks>
/// Every server failure is surfaced through <see cref="ScreenViewModel.ErrorMessage"/>; the screen never
/// throws and never removes a row optimistically. A delete is a two-step flow so a stray click cannot
/// destroy a character.
/// </remarks>
public sealed class CharacterSelectViewModel : ScreenViewModel
{
    private readonly IClientSessionCommands _commands;
    private readonly IScreenNavigator _navigator;
    private CharacterListItemViewModel? _selectedCharacter;
    private CharacterListItemViewModel? _pendingDeletion;
    private string _newCharacterName = string.Empty;
    private bool _hasLoaded;

    /// <summary>Creates the character select screen.</summary>
    /// <param name="commands">The session port.</param>
    /// <param name="navigator">The navigator.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public CharacterSelectViewModel(IClientSessionCommands commands, IScreenNavigator navigator)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(navigator);

        _commands = commands;
        _navigator = navigator;

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => IsNotBusy, ShowUnexpected);
        CreateCommand = new AsyncRelayCommand(CreateAsync, () => IsNotBusy, ShowUnexpected);
        EnterWorldCommand = new AsyncRelayCommand(EnterWorldAsync, () => IsNotBusy && SelectedCharacter is not null, ShowUnexpected);
        DeleteCommand = new RelayCommand(
            RequestDelete,
            () => IsNotBusy && SelectedCharacter is not null && !HasPendingDeletion);
        ConfirmDeleteCommand = new AsyncRelayCommand(ConfirmDeleteAsync, () => IsNotBusy && HasPendingDeletion, ShowUnexpected);
        CancelDeleteCommand = new RelayCommand(CancelDelete, () => HasPendingDeletion);
        BackCommand = new AsyncRelayCommand(BackAsync, () => IsNotBusy, ShowUnexpected);
    }

    /// <summary>The account's characters.</summary>
    public ObservableCollection<CharacterListItemViewModel> Characters { get; } = [];

    /// <summary>The selected character, or <see langword="null"/>.</summary>
    public CharacterListItemViewModel? SelectedCharacter
    {
        get => _selectedCharacter;
        set
        {
            if (SetProperty(ref _selectedCharacter, value))
            {
                RaiseCommandStates();
            }
        }
    }

    /// <summary>The name being typed for a new character.</summary>
    public string NewCharacterName
    {
        get => _newCharacterName;
        set => SetProperty(ref _newCharacterName, value ?? string.Empty);
    }

    /// <summary>The character awaiting delete confirmation, or <see langword="null"/>.</summary>
    public CharacterListItemViewModel? PendingDeletion
    {
        get => _pendingDeletion;
        private set
        {
            if (SetProperty(ref _pendingDeletion, value))
            {
                OnPropertyChanged(nameof(HasPendingDeletion));
                OnPropertyChanged(nameof(PendingDeletionName));
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Returns whether a delete confirmation is open.</summary>
    public bool HasPendingDeletion => _pendingDeletion is not null;

    /// <summary>The name shown in the delete confirmation.</summary>
    public string PendingDeletionName => _pendingDeletion?.Name ?? string.Empty;

    /// <summary>Returns whether the list has been fetched at least once.</summary>
    public bool HasLoaded
    {
        get => _hasLoaded;
        private set
        {
            if (SetProperty(ref _hasLoaded, value))
            {
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    /// <summary>Returns whether the loaded list is empty.</summary>
    public bool IsEmpty => _hasLoaded && Characters.Count == 0;

    /// <summary>The empty-list message.</summary>
    public string EmptyMessage => UiStrings.NoCharacters;

    /// <summary>Reloads the list from the session.</summary>
    public AsyncRelayCommand RefreshCommand { get; }

    /// <summary>Creates a character.</summary>
    public AsyncRelayCommand CreateCommand { get; }

    /// <summary>Enters the world with the selected character.</summary>
    public AsyncRelayCommand EnterWorldCommand { get; }

    /// <summary>Starts the delete confirmation for the selected character.</summary>
    public RelayCommand DeleteCommand { get; }

    /// <summary>Confirms the pending delete.</summary>
    public AsyncRelayCommand ConfirmDeleteCommand { get; }

    /// <summary>Cancels the pending delete.</summary>
    public RelayCommand CancelDeleteCommand { get; }

    /// <summary>Returns to the login screen.</summary>
    public AsyncRelayCommand BackCommand { get; }

    /// <summary>Fetches the character list.</summary>
    /// <returns>A task that completes when the list is current.</returns>
    public async Task LoadAsync()
    {
        IsBusy = true;
        ClearError();
        RaiseCommandStates();

        try
        {
            CharacterListResult result = await _commands.ListCharactersAsync(CancellationToken.None).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                ShowError(result.Error ?? UiStrings.UnexpectedFailure);
                return;
            }

            string? previous = SelectedCharacter?.Id;
            Characters.Clear();
            foreach (CharacterSummary summary in result.Characters)
            {
                Characters.Add(new CharacterListItemViewModel(summary));
            }

            SelectedCharacter = previous is null
                ? null
                : Characters.FirstOrDefault(item => string.Equals(item.Id, previous, StringComparison.Ordinal));
            HasLoaded = true;
            OnPropertyChanged(nameof(IsEmpty));
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private async Task CreateAsync()
    {
        string name = NewCharacterName.Trim();
        string? validation = AccountRules.ValidateCharacterName(name);
        if (validation is not null)
        {
            ShowError(validation);
            return;
        }

        IsBusy = true;
        ClearError();
        RaiseCommandStates();

        try
        {
            ClientCommandResult result = await _commands
                .CreateCharacterAsync(name, CancellationToken.None)
                .ConfigureAwait(true);

            if (!result.Succeeded)
            {
                ShowError(result.Error ?? UiStrings.UnexpectedFailure);
                return;
            }

            NewCharacterName = string.Empty;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }

        await LoadAsync().ConfigureAwait(true);
    }

    private async Task ConfirmDeleteAsync()
    {
        if (PendingDeletion is not { } target)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        RaiseCommandStates();

        try
        {
            ClientCommandResult result = await _commands
                .DeleteCharacterAsync(target.Id, CancellationToken.None)
                .ConfigureAwait(true);

            if (!result.Succeeded)
            {
                ShowError(result.Error ?? UiStrings.UnexpectedFailure);
                return;
            }

            PendingDeletion = null;
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }

        await LoadAsync().ConfigureAwait(true);
    }

    private async Task EnterWorldAsync()
    {
        if (SelectedCharacter is not { } character)
        {
            ShowError(UiStrings.CharacterRequired);
            return;
        }

        IsBusy = true;
        ClearError();
        RaiseCommandStates();

        try
        {
            ClientCommandResult result = await _commands
                .SelectCharacterAsync(character.Id, CancellationToken.None)
                .ConfigureAwait(true);

            if (!result.Succeeded)
            {
                ShowError(result.Error ?? UiStrings.UnexpectedFailure);
                return;
            }

            await _navigator.ShowGameAsync().ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private async Task BackAsync()
    {
        await _commands.DisconnectAsync(CancellationToken.None).ConfigureAwait(true);
        await _navigator.ShowLoginAsync().ConfigureAwait(true);
    }

    private void RequestDelete()
    {
        if (SelectedCharacter is { } target)
        {
            PendingDeletion = target;
        }
    }

    private void CancelDelete() => PendingDeletion = null;

    private void RaiseCommandStates()
    {
        RefreshCommand.RaiseCanExecuteChanged();
        CreateCommand.RaiseCanExecuteChanged();
        EnterWorldCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
        ConfirmDeleteCommand.RaiseCanExecuteChanged();
        CancelDeleteCommand.RaiseCanExecuteChanged();
        BackCommand.RaiseCanExecuteChanged();
    }
}
