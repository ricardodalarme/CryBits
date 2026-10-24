using Avalonia.Controls;
using CryBits.Client.Runtime.Events;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.Client.UI.Views;
using CryBits.Core.Ids;
using CryBits.UI.Hud;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The game screen: HUD pumping, chat, toasts, overlays, and the connection overlay.
/// </summary>
public sealed class GameViewModelTests
{
    [Fact]
    public Task Pump_CopiesTheTypedViewStateFromTheEventSource() => AvaloniaTestHost.Run(() =>
    {
        var source = new FakeReplicaSource { LocalPlayerKey = new EntityKey(new Guid("bbbbbbbb-0000-0000-0000-000000000001")) };
        source.Entities.Add(TestGame.Entity(source.LocalPlayerKey, "Aria", hp: 55));
        var adapter = new ClientUiEventAdapter(
            new ClientEventStream(),
            source,
            new FixedItemLabels(),
            new ClientUiOptions());
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _, events: adapter);

        viewModel.Pump();

        Assert.Equal("Aria", viewModel.ViewState.PlayerName);
        Assert.Equal(55, viewModel.ViewState.Vitals.Hp);
    });

    [Fact]
    public Task Pump_IdleScreen_KeepsTheViewStateAndChatArrayReferenceEqual() => AvaloniaTestHost.Run(() =>
    {
        var source = new FakeReplicaSource { LocalPlayerKey = new EntityKey(new Guid("bbbbbbbb-0000-0000-0000-000000000003")) };
        source.Entities.Add(TestGame.Entity(source.LocalPlayerKey, "Aria", hp: 77));
        var stream = new ClientEventStream();
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels(), new ClientUiOptions());
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _, events: adapter);

        stream.Publish(ClientEvent.Chat(1, source.LocalPlayerKey, ChatChannel.Local, "hello"));
        viewModel.Pump();
        HudViewState first = viewModel.ViewState;
        var chat = first.Chat;

        viewModel.Pump();

        Assert.Same(first, viewModel.ViewState);
        Assert.True(chat.Equals(viewModel.ViewState.Chat));
        Assert.Equal(2, viewModel.Frame);
    });

    [Fact]
    public Task Pump_FromABackgroundThread_IsRejected() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _);

        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                viewModel.Pump();
            }
            catch (Exception exception)
            {
                captured = exception;
            }
        });

        thread.Start();
        thread.Join();

        Assert.IsType<InvalidOperationException>(captured);
    });

    [Fact]
    public Task GameView_StartsAndStopsTheFrameTicker() => AvaloniaTestHost.Run(() =>
    {
        var ticker = new RecordingFrameTicker();
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _, frameTicker: ticker);
        var view = new GameView { DataContext = viewModel };
        var window = new Window { Width = 800, Height = 600, Content = view };

        try
        {
            window.Show();
            AvaloniaTestHost.Pump();

            Assert.True(ticker.IsRunning);
            Assert.Equal(1, ticker.StartCount);
            Assert.NotNull(ticker.Callback);

            ticker.Tick();
            Assert.Equal(1, viewModel.Frame);

            window.Content = null;
            AvaloniaTestHost.Pump();

            Assert.False(ticker.IsRunning);
            Assert.Equal(1, ticker.StopCount);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Toast_ExpiresAfterItsBoundedLifetime() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _);
        viewModel.AddToast(new ToastViewModel("ephemeral", ToastSeverity.Info));

        for (var index = 0; index < GameViewModel.ToastLifetimeFrames; index++)
        {
            viewModel.Pump();
        }

        Assert.Empty(viewModel.Toasts);
    });

    [Fact]
    public async Task SendChat_EmptyMessage_ShowsAWarningWithoutCallingTheSession()
    {
        GameViewModel viewModel = TestGame.Create(out RecordingSessionCommands commands, out _, out _, out _);

        await viewModel.SendChatCommand.ExecuteAsync();

        Assert.Contains(viewModel.Toasts, t => t.Message == UiStrings.ChatMessageRequired);
        Assert.Null(commands.LastChatMessage);
    }

    [Fact]
    public async Task SendChat_TrimsAndClearsOnSuccess()
    {
        GameViewModel viewModel = TestGame.Create(out RecordingSessionCommands commands, out _, out _, out _);
        viewModel.ChatInput = "  hello  ";

        await viewModel.SendChatCommand.ExecuteAsync();

        Assert.Equal("hello", commands.LastChatMessage);
        Assert.Equal(string.Empty, viewModel.ChatInput);
    }

    [Fact]
    public async Task SendChat_Failure_ShowsTheServerMessageAsAToast()
    {
        GameViewModel viewModel = TestGame.Create(out RecordingSessionCommands commands, out _, out _, out _);
        commands.ChatResult = ClientCommandResult.Fail("You are muted.");

        viewModel.ChatInput = "hello";
        await viewModel.SendChatCommand.ExecuteAsync();

        Assert.Contains(viewModel.Toasts, t => t.IsError && t.Message == "You are muted.");
    }

    [Fact]
    public void OpeningAnOverlay_TakesAModalLease_AndClosingReleasesIt()
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, out _);

        viewModel.OpenInventoryCommand.Execute(null);

        Assert.True(viewModel.IsOverlayOpen);
        Assert.Equal(1, focus.ModalDepth);
        Assert.IsType<InventoryOverlayViewModel>(viewModel.ActiveOverlay);

        viewModel.CloseOverlayCommand.Execute(null);

        Assert.False(viewModel.IsOverlayOpen);
        Assert.Equal(0, focus.ModalDepth);
        Assert.Null(viewModel.ActiveOverlay);
    }

    [Fact]
    public void OverlayCloseRequested_ClosesTheOverlay()
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, out _);
        viewModel.OpenSettingsCommand.Execute(null);

        var overlay = Assert.IsType<SettingsOverlayViewModel>(viewModel.ActiveOverlay);
        overlay.CloseCommand.Execute(null);

        Assert.False(viewModel.IsOverlayOpen);
        Assert.Equal(0, focus.ModalDepth);
    }

    [Fact]
    public void OpeningASecondOverlay_IsIgnoredWhileOneIsOpen()
    {
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _);

        viewModel.OpenShopCommand.Execute(null);
        OverlayViewModel first = viewModel.ActiveOverlay!;
        viewModel.OpenPartyCommand.Execute(null);

        Assert.Same(first, viewModel.ActiveOverlay);
    }

    [Fact]
    public Task InventoryOverlay_LoadsTheReplicatedInventory() => AvaloniaTestHost.Run(() =>
    {
        var source = new FakeReplicaSource
        {
            LocalPlayerKey = new EntityKey(new Guid("bbbbbbbb-0000-0000-0000-000000000002")),
            Inventory = TestGame.InventoryWithOneItem(),
        };
        var adapter = new ClientUiEventAdapter(
            new ClientEventStream(),
            source,
            new FixedItemLabels { Label = "Health Potion" },
            new ClientUiOptions());
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _, events: adapter, labels: new FixedItemLabels { Label = "Health Potion" });

        viewModel.Pump();
        viewModel.OpenInventoryCommand.Execute(null);

        var overlay = Assert.IsType<InventoryOverlayViewModel>(viewModel.ActiveOverlay);
        Assert.False(overlay.IsEmpty);
        Assert.Equal("Health Potion x3", overlay.Slots[0].Display);
    });

    [Fact]
    public void Toasts_AreBounded()
    {
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _);

        for (var index = 0; index < 8; index++)
        {
            viewModel.AddToast(new ToastViewModel(FormattableString.Invariant($"toast {index}"), ToastSeverity.Info));
        }

        Assert.Equal(5, viewModel.Toasts.Count);
        Assert.Equal("toast 7", viewModel.Toasts[^1].Message);
    }

    [Fact]
    public void ShowDisconnected_OpensTheReconnectOverlay()
    {
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _);

        viewModel.ShowDisconnected();

        Assert.True(viewModel.IsDisconnected);
        Assert.False(viewModel.IsConnected);
        Assert.Equal(UiStrings.ConnectionLost, viewModel.ConnectionMessage);
        Assert.True(viewModel.ReconnectCommand.CanExecute(null));
    }

    [Fact]
    public void ShowDisconnected_ClosesAnOpenModalAndReleasesItsLease()
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, out _);
        viewModel.OpenInventoryCommand.Execute(null);
        Assert.Equal(1, focus.ModalDepth);

        viewModel.ShowDisconnected();

        Assert.False(viewModel.IsOverlayOpen);
        Assert.Equal(0, focus.ModalDepth);
        Assert.True(viewModel.IsDisconnected);
    }

    [Fact]
    public async Task Reconnect_Failure_KeepsTheOverlayAndShowsTheError()
    {
        GameViewModel viewModel = TestGame.Create(out RecordingSessionCommands commands, out _, out _, out _);
        viewModel.ShowDisconnected();
        commands.ReconnectResult = ClientCommandResult.Fail("Server still restarting.");

        await viewModel.ReconnectCommand.ExecuteAsync();

        Assert.True(viewModel.IsDisconnected);
        Assert.Equal("Server still restarting.", viewModel.ConnectionMessage);
        Assert.False(viewModel.IsReconnecting);
    }

    [Fact]
    public async Task Reconnect_Success_ClosesTheOverlayAndToasts()
    {
        GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _);
        viewModel.ShowDisconnected();

        await viewModel.ReconnectCommand.ExecuteAsync();

        Assert.False(viewModel.IsDisconnected);
        Assert.Equal(string.Empty, viewModel.ConnectionMessage);
        Assert.Contains(viewModel.Toasts, t => t.Message == UiStrings.Reconnected);
    }

    [Fact]
    public async Task ReturnToLogin_DisconnectsAndNavigates()
    {
        GameViewModel viewModel = TestGame.Create(
            out RecordingSessionCommands commands,
            out _,
            out _,
            out RecordingNavigator navigator);
        viewModel.OpenShopCommand.Execute(null);

        await viewModel.ReturnToLoginCommand.ExecuteAsync();

        Assert.Equal(1, commands.DisconnectCount);
        Assert.Equal(1, navigator.LoginCount);
        Assert.False(viewModel.IsOverlayOpen);
    }

    [Fact]
    public void SetChatFocus_DrivesTheFocusCoordinator()
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, out _);

        viewModel.SetChatFocus(true);
        Assert.True(viewModel.IsChatInputFocused);
        Assert.True(focus.IsTextInputFocused);
        Assert.True(focus.IsUiFocused);

        viewModel.SetChatFocus(false);
        Assert.False(viewModel.IsChatInputFocused);
        Assert.False(focus.IsUiFocused);
    }

    [Fact]
    public void HullId_IsStable()
    {
        // Guards the id literals the document and the screen share from an accidental rename.
        Assert.Equal("hud.health-bar", HudElementIds.HealthBar.Value);
        Assert.Equal("hud.chat-log", HudElementIds.ChatLog.Value);
    }
}
