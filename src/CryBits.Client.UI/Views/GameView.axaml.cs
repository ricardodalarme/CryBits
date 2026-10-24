using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.Views.Controls;
using System.ComponentModel;

namespace CryBits.Client.UI.Views;

/// <summary>
/// The game screen view: viewport host, HUD, chat, toasts, connection overlay, and modals.
/// </summary>
/// <remarks>
/// <para>
/// The view owns the toolkit plumbing that a view model cannot: it attaches the input-focus scope so a text
/// box suppresses gameplay input, traps focus while a modal is open and restores it on close, sends Enter
/// from the chat box, and closes a modal on Escape. Every other action is a compiled binding to a command.
/// </para>
/// <para>
/// The viewport itself is an <see cref="IGameViewportHost"/> behind a control, so the view never sees a
/// platform surface or a graphics device.
/// </para>
/// <para>
/// The view starts the <see cref="IGameFrameTicker"/> when it attaches and stops it when it detaches. The
/// default host-driven ticker is inert: W8-H calls <see cref="GameViewModel.Pump"/> on the UI thread after
/// its client loop drains the event stream; a host that prefers a dispatcher timer supplies its own ticker.
/// </para>
/// </remarks>
public sealed partial class GameView : UserControl
{
    private GameViewModel? _viewModel;
    private InputFocusScope? _focusScope;
    private ModalFocusScope? _modalScope;
    private TextBox? _chatInput;

    /// <summary>Creates the view.</summary>
    public GameView()
    {
        AvaloniaXamlLoader.Load(this);
        AddHandler(KeyDownEvent, OnTunnelKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += OnDataContextChanged;
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _chatInput = this.FindControl<TextBox>("ChatInput");
        if (_chatInput is not null)
        {
            _chatInput.GotFocus += OnChatGotFocus;
            _chatInput.LostFocus += OnChatLostFocus;
        }

        BindViewModel();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        ReleaseModalFocus();
        _focusScope?.Dispose();
        _focusScope = null;

        if (_chatInput is not null)
        {
            _chatInput.GotFocus -= OnChatGotFocus;
            _chatInput.LostFocus -= OnChatLostFocus;
            _chatInput = null;
        }

        if (_viewModel is not null)
        {
            _viewModel.StopFrames();
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnDataContextChanged(object? sender, EventArgs e) => BindViewModel();

    private void BindViewModel()
    {
        GameViewModel? next = DataContext as GameViewModel;
        if (!ReferenceEquals(next, _viewModel))
        {
            if (_viewModel is not null)
            {
                _viewModel.StopFrames();
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            }

            _viewModel = next;
            if (_viewModel is not null)
            {
                _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            }
        }

        AttachFocusScope();
        SyncModalFocus();

        if (TopLevel.GetTopLevel(this) is not null)
        {
            _viewModel?.StartFrames();
        }
    }

    private void AttachFocusScope()
    {
        if (_focusScope is null && _viewModel is not null && TopLevel.GetTopLevel(this) is not null)
        {
            _focusScope = InputFocusScope.Attach(this, _viewModel.Focus);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameViewModel.IsOverlayOpen))
        {
            SyncModalFocus();
        }
    }

    private void SyncModalFocus()
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        if (viewModel.IsOverlayOpen)
        {
            // The overlay view is created by the ContentControl during the next layout pass. Trapping in
            // the property-changed callback would inspect a container that is not visible yet and find no
            // focusable control, so the trap runs once the layout pass has produced the modal content.
            Dispatcher.UIThread.Post(TryTrapModal, DispatcherPriority.Loaded);
            return;
        }

        ReleaseModalFocus();
    }

    private void TryTrapModal()
    {
        if (_viewModel is not { IsOverlayOpen: true } || _modalScope is not null)
        {
            return;
        }

        if (this.FindControl<Border>("ModalLayer") is not { } modalLayer)
        {
            return;
        }

        modalLayer.UpdateLayout();
        _modalScope = ModalFocusScope.Trap(modalLayer);
    }

    private void ReleaseModalFocus()
    {
        _modalScope?.Dispose();
        _modalScope = null;
    }

    private void OnChatGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (DataContext is GameViewModel viewModel)
        {
            viewModel.SetChatFocus(true);
        }
    }

    private void OnChatLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (DataContext is GameViewModel viewModel)
        {
            viewModel.SetChatFocus(false);
        }
    }

    private void OnTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        if (e.Key == Key.Escape && viewModel.IsOverlayOpen)
        {
            viewModel.CloseOverlayCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter || _chatInput is not { IsFocused: true })
        {
            return;
        }

        if (viewModel.SendChatCommand.CanExecute(null))
        {
            viewModel.SendChatCommand.Execute(null);
        }

        e.Handled = true;
    }
}
