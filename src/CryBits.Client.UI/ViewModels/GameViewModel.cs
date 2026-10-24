using Avalonia.Threading;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.Client.UI.Views.Controls;
using CryBits.UI.Hud;
using System.Collections.ObjectModel;

namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// The game screen: HUD, chat, toasts, modal overlays, and the disconnect/reconnect overlay.
/// </summary>
/// <remarks>
/// <para>
/// The screen binds the typed <see cref="HudBinder"/> to the typed event source. It never reads a packet or
/// a protocol type, and it never writes to the client runtime: a chat line and a reconnect request go
/// through <see cref="IClientSessionCommands"/>.
/// </para>
/// <para>
/// <see cref="Pump"/> is the only state-update entry point. The game view starts the
/// <see cref="IGameFrameTicker"/> seam when it attaches; the default host-driven ticker leaves the cadence to
/// W8-H, which must call <see cref="Pump"/> on the UI thread after draining the single-threaded client
/// stream. A headless test calls it directly. Nothing here reads a wall clock or spawns a thread.
/// </para>
/// <para>
/// Modal focus is owned here, not by the overlays: opening a modal takes a lease from
/// <see cref="IUiFocusCoordinator"/>, and closing it releases the lease. The view traps and restores the
/// keyboard focus; the coordinator's lease is what suppresses gameplay input.
/// </para>
/// </remarks>
public sealed class GameViewModel : ScreenViewModel
{
    private readonly HudBinder _binder;
    private readonly IClientUiEventSource _events;
    private readonly IUiFocusCoordinator _focus;
    private readonly IScreenNavigator _navigator;
    private readonly IClientSessionCommands _commands;
    private readonly IOverlayViewModelFactory _overlays;
    private readonly IItemLabelResolver _labels;
    private readonly IGameViewportHost _viewportHost;
    private readonly IGameFrameTicker _frameTicker;

    private HudViewState _viewState = HudViewState.Empty;
    private long _frame;
    private OverlayViewModel? _activeOverlay;
    private IDisposable? _modalLease;
    private string _chatInput = string.Empty;
    private bool _isChatInputFocused;
    private bool _isDisconnected;
    private bool _isReconnecting;
    private string _connectionMessage = string.Empty;
    private string _targetName = string.Empty;

    /// <summary>Creates the game screen.</summary>
    /// <param name="binder">The typed HUD binder.</param>
    /// <param name="events">The typed client event source.</param>
    /// <param name="focus">The focus coordinator the runtime router also reads.</param>
    /// <param name="navigator">The navigator for leaving the world.</param>
    /// <param name="commands">The session port.</param>
    /// <param name="overlays">The overlay factory.</param>
    /// <param name="labels">The item-label resolver.</param>
    /// <param name="viewportHost">The game viewport host the game view embeds.</param>
    /// <param name="frameTicker">The frame driver, or <see langword="null"/> for the host-driven default.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public GameViewModel(
        HudBinder binder,
        IClientUiEventSource events,
        IUiFocusCoordinator focus,
        IScreenNavigator navigator,
        IClientSessionCommands commands,
        IOverlayViewModelFactory overlays,
        IItemLabelResolver labels,
        IGameViewportHost viewportHost,
        IGameFrameTicker? frameTicker = null)
    {
        ArgumentNullException.ThrowIfNull(binder);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(overlays);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(viewportHost);

        _binder = binder;
        _events = events;
        _focus = focus;
        _navigator = navigator;
        _commands = commands;
        _overlays = overlays;
        _labels = labels;
        _viewportHost = viewportHost;
        _frameTicker = frameTicker ?? new HostDrivenGameFrameTicker();

        SendChatCommand = new AsyncRelayCommand(SendChatAsync, CanSendChat, ShowUnexpected);
        OpenInventoryCommand = new RelayCommand(() => OpenOverlay(OverlayKind.Inventory));
        OpenShopCommand = new RelayCommand(() => OpenOverlay(OverlayKind.Shop));
        OpenPartyCommand = new RelayCommand(() => OpenOverlay(OverlayKind.Party));
        OpenTradeCommand = new RelayCommand(() => OpenOverlay(OverlayKind.Trade));
        OpenSettingsCommand = new RelayCommand(() => OpenOverlay(OverlayKind.Settings));
        CloseOverlayCommand = new RelayCommand(CloseOverlay, () => IsOverlayOpen);
        ReconnectCommand = new AsyncRelayCommand(ReconnectAsync, () => !IsReconnecting, ShowUnexpected);
        ReturnToLoginCommand = new AsyncRelayCommand(ReturnToLoginAsync, () => IsNotBusy, ShowUnexpected);
    }

    /// <summary>The typed HUD binder the HUD control renders.</summary>
    public HudBinder Binder => _binder;

    /// <summary>The focus coordinator the runtime router also reads.</summary>
    public IUiFocusCoordinator Focus => _focus;

    /// <summary>The game viewport host the game view embeds.</summary>
    public IGameViewportHost ViewportHost => _viewportHost;

    /// <summary>The frame driver the game view starts and stops.</summary>
    public IGameFrameTicker FrameTicker => _frameTicker;

    /// <summary>The number of frames pumped since the screen was created.</summary>
    public long Frame => _frame;

    /// <summary>The number of frames a toast remains visible after it is added.</summary>
    public const int ToastLifetimeFrames = 120;

    /// <summary>The latest bound view state.</summary>
    public HudViewState ViewState
    {
        get => _viewState;
        private set => SetProperty(ref _viewState, value);
    }

    /// <summary>The active modal overlay, or <see langword="null"/>.</summary>
    public OverlayViewModel? ActiveOverlay
    {
        get => _activeOverlay;
        private set
        {
            if (SetProperty(ref _activeOverlay, value))
            {
                OnPropertyChanged(nameof(IsOverlayOpen));
                OnPropertyChanged(nameof(IsOverlayClosed));
                CloseOverlayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Returns whether a modal overlay is open.</summary>
    public bool IsOverlayOpen => _activeOverlay is not null;

    /// <summary>Returns whether no modal overlay is open.</summary>
    public bool IsOverlayClosed => _activeOverlay is null;

    /// <summary>The transient notifications, newest last.</summary>
    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    /// <summary>The chat input text.</summary>
    public string ChatInput
    {
        get => _chatInput;
        set
        {
            if (SetProperty(ref _chatInput, value ?? string.Empty))
            {
                SendChatCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Returns whether the chat input has the keyboard.</summary>
    public bool IsChatInputFocused
    {
        get => _isChatInputFocused;
        private set => SetProperty(ref _isChatInputFocused, value);
    }

    /// <summary>Returns whether the disconnect overlay is visible.</summary>
    public bool IsDisconnected
    {
        get => _isDisconnected;
        private set
        {
            if (SetProperty(ref _isDisconnected, value))
            {
                OnPropertyChanged(nameof(IsConnected));
            }
        }
    }

    /// <summary>Returns whether the session is believed to be live.</summary>
    public bool IsConnected => !_isDisconnected;

    /// <summary>Returns whether a reconnect attempt is running.</summary>
    public bool IsReconnecting
    {
        get => _isReconnecting;
        private set
        {
            if (SetProperty(ref _isReconnecting, value))
            {
                ReconnectCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>The connection status message shown by the overlay.</summary>
    public string ConnectionMessage
    {
        get => _connectionMessage;
        private set => SetProperty(ref _connectionMessage, value ?? string.Empty);
    }

    /// <summary>The selected target's display name, or empty.</summary>
    public string TargetName
    {
        get => _targetName;
        set
        {
            if (SetProperty(ref _targetName, value ?? string.Empty))
            {
                _events.SetTarget(_targetName);
            }
        }
    }

    /// <summary>Sends the chat input.</summary>
    public AsyncRelayCommand SendChatCommand { get; }

    /// <summary>Opens the inventory overlay.</summary>
    public RelayCommand OpenInventoryCommand { get; }

    /// <summary>Opens the shop overlay.</summary>
    public RelayCommand OpenShopCommand { get; }

    /// <summary>Opens the party overlay.</summary>
    public RelayCommand OpenPartyCommand { get; }

    /// <summary>Opens the trade overlay.</summary>
    public RelayCommand OpenTradeCommand { get; }

    /// <summary>Opens the settings overlay.</summary>
    public RelayCommand OpenSettingsCommand { get; }

    /// <summary>Closes the active overlay.</summary>
    public RelayCommand CloseOverlayCommand { get; }

    /// <summary>Reconnects after a lost connection.</summary>
    public AsyncRelayCommand ReconnectCommand { get; }

    /// <summary>Leaves the world and returns to the login screen.</summary>
    public AsyncRelayCommand ReturnToLoginCommand { get; }

    /// <summary>Starts driving the screen from the configured frame ticker.</summary>
    /// <remarks>The game view calls this when it attaches; the ticker decides the cadence.</remarks>
    public void StartFrames() => _frameTicker.Start(Pump);

    /// <summary>Stops the frame ticker.</summary>
    /// <remarks>The game view calls this when it detaches, so a hidden screen stops updating.</remarks>
    public void StopFrames() => _frameTicker.Stop();

    /// <summary>Drains the client events and updates the HUD state.</summary>
    /// <remarks>
    /// <para>
    /// Called by the client host on the UI thread (the event stream is single-threaded) and directly by
    /// tests. The host must drain the stream and publish the replica before calling this; the ticker seam
    /// only schedules the call.
    /// </para>
    /// <para>
    /// The view state is published only when its content changed, so pumping an idle screen twice leaves
    /// <see cref="ViewState"/> reference-equal. Toasts age by pumped frames and expire after
    /// <see cref="ToastLifetimeFrames"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">Called from a thread other than the Avalonia UI thread.</exception>
    public void Pump()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            throw new InvalidOperationException(
                "GameViewModel.Pump must run on the Avalonia UI thread; marshal the client-loop update first.");
        }

        _frame++;
        ExpireToasts();

        if (IsChatInputFocused)
        {
            _events.MarkChatRead();
        }

        var notifications = _events.Drain();
        foreach (UiNotification notification in notifications)
        {
            AddToast(new ToastViewModel(notification.Message, notification.Severity));
        }

        ViewState = _events.ViewState;

        if (ActiveOverlay is InventoryOverlayViewModel inventory)
        {
            inventory.Load(_events.LocalInventory, _labels);
        }
    }

    /// <summary>Reports a lost connection and shows the reconnect overlay.</summary>
    /// <param name="message">The player-safe message, or <see langword="null"/> for the default.</param>
    public void ShowDisconnected(string? message = null)
    {
        // A modal must not sit on top of the reconnect overlay; closing it also releases the focus lease so
        // the reconnect controls are reachable.
        CloseOverlay();
        IsDisconnected = true;
        IsReconnecting = false;
        ConnectionMessage = message ?? UiStrings.ConnectionLost;
    }

    /// <summary>Reports a restored connection and hides the reconnect overlay.</summary>
    public void ShowConnected()
    {
        IsDisconnected = false;
        IsReconnecting = false;
        ConnectionMessage = string.Empty;
        AddToast(new ToastViewModel(UiStrings.Reconnected, ToastSeverity.Success));
    }

    /// <summary>Reports that the chat input gained or lost the keyboard.</summary>
    /// <param name="focused">Whether the input is focused.</param>
    /// <remarks>
    /// This is the text-input half of the focus contract. The view control calls it from the visual tree;
    /// the runtime router sees the same coordinator, so gameplay input is suppressed while it is true.
    /// </remarks>
    public void SetChatFocus(bool focused)
    {
        IsChatInputFocused = focused;
        _focus.SetTextInputFocused(focused);

        if (focused)
        {
            _events.MarkChatRead();
        }
    }

    /// <summary>Adds a toast and keeps the visible list bounded.</summary>
    /// <param name="toast">The toast to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="toast"/> is <see langword="null"/>.</exception>
    public void AddToast(ToastViewModel toast)
    {
        ArgumentNullException.ThrowIfNull(toast);

        Toasts.Add(toast with { CreatedFrame = _frame });
        while (Toasts.Count > 5)
        {
            Toasts.RemoveAt(0);
        }
    }

    private void ExpireToasts()
    {
        while (Toasts.Count > 0 && _frame - Toasts[0].CreatedFrame >= ToastLifetimeFrames)
        {
            Toasts.RemoveAt(0);
        }
    }

    private void OpenOverlay(OverlayKind kind)
    {
        if (ActiveOverlay is not null)
        {
            return;
        }

        OverlayViewModel overlay = _overlays.Create(kind);
        if (overlay is InventoryOverlayViewModel inventory)
        {
            inventory.Load(_events.LocalInventory, _labels);
        }

        overlay.CloseRequested += OnOverlayCloseRequested;
        _modalLease = _focus.EnterModal();
        ActiveOverlay = overlay;
    }

    private void CloseOverlay()
    {
        if (ActiveOverlay is { } overlay)
        {
            overlay.CloseRequested -= OnOverlayCloseRequested;
        }

        _modalLease?.Dispose();
        _modalLease = null;
        ActiveOverlay = null;
    }

    private void OnOverlayCloseRequested(object? sender, EventArgs e) => CloseOverlay();

    private bool CanSendChat() => IsNotBusy && !string.IsNullOrWhiteSpace(_chatInput);

    private async Task SendChatAsync()
    {
        string message = ChatInput.Trim();
        if (message.Length == 0)
        {
            AddToast(new ToastViewModel(UiStrings.ChatMessageRequired, ToastSeverity.Warning));
            return;
        }

        IsBusy = true;
        try
        {
            ClientCommandResult result = await _commands
                .SendChatAsync(message, CancellationToken.None)
                .ConfigureAwait(true);

            if (!result.Succeeded)
            {
                AddToast(new ToastViewModel(result.Error ?? UiStrings.UnexpectedFailure, ToastSeverity.Error));
                return;
            }

            ChatInput = string.Empty;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReconnectAsync()
    {
        IsReconnecting = true;
        ConnectionMessage = UiStrings.Reconnecting;

        try
        {
            ClientCommandResult result = await _commands.ReconnectAsync(CancellationToken.None).ConfigureAwait(true);
            if (!result.Succeeded)
            {
                ConnectionMessage = result.Error ?? UiStrings.ConnectionLost;
                return;
            }

            ShowConnected();
        }
        finally
        {
            IsReconnecting = false;
        }
    }

    private async Task ReturnToLoginAsync()
    {
        IsBusy = true;
        try
        {
            await _commands.DisconnectAsync(CancellationToken.None).ConfigureAwait(true);
            CloseOverlay();
            await _navigator.ShowLoginAsync().ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
