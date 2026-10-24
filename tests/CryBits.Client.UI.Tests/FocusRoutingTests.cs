using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Client.Runtime.Input;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.Views;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// Focus routing between Avalonia and the runtime's input router (ADR-041).
/// </summary>
public sealed class FocusRoutingTests
{
    [Fact]
    public Task TextInputFocus_SuppressesGameplayInputAndDropsOneShots() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, navigator: out _);
        GameView view = Show(viewModel);
        var router = new InputRouter(focus);

        TextBox chat = view.FindControl<TextBox>("ChatInput")!;
        router.SetMove(Direction.Right, MovementMode.Walk);
        router.SetAttackPressed();

        Assert.True(chat.Focus());
        AvaloniaTestHost.Pump();

        Assert.True(focus.IsUiFocused);
        Assert.True(focus.IsTextInputFocused);
        Assert.True(router.IsSuppressed);

        InputFrame frame = router.Capture();
        Assert.True(frame.IsEmpty);
        Assert.Null(frame.MoveDirection);

        // The one-shot was dropped by the suppressed capture, not queued for later.
        Assert.True(router.Capture().IsEmpty);
    });

    [Fact]
    public Task LosingTextInputFocus_ResumesHeldMovement() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, navigator: out _);
        GameView view = Show(viewModel);
        var router = new InputRouter(focus);

        TextBox chat = view.FindControl<TextBox>("ChatInput")!;
        Assert.True(chat.Focus());
        AvaloniaTestHost.Pump();

        router.SetMove(Direction.Left, MovementMode.Run);
        Assert.True(router.Capture().IsEmpty);

        view.Focusable = true;
        Assert.True(view.Focus());
        AvaloniaTestHost.Pump();

        Assert.False(focus.IsUiFocused);
        InputFrame frame = router.Capture();
        Assert.Equal(Direction.Left, frame.MoveDirection);
        Assert.Equal(MovementMode.Run, frame.MoveMode);
    });

    [Fact]
    public Task TextTypedWhileTheUiIsFocused_ReachesOnlyAvalonia() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, navigator: out _);
        GameView view = Show(viewModel);
        var router = new InputRouter(focus);

        TextBox chat = view.FindControl<TextBox>("ChatInput")!;
        Assert.True(chat.Focus());
        AvaloniaTestHost.Pump();

        Window window = (Window)TopLevel.GetTopLevel(view)!;
        window.KeyTextInput("hello");
        AvaloniaTestHost.Pump();

        Assert.Equal("hello", viewModel.ChatInput);
        Assert.True(router.Capture().IsEmpty);
    });

    [Fact]
    public Task Modal_TrapsFocusAndRestoresItOnClose() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, navigator: out _);
        GameView view = Show(viewModel);

        TextBox chat = view.FindControl<TextBox>("ChatInput")!;
        Assert.True(chat.Focus());
        AvaloniaTestHost.Pump();
        Assert.Same(chat, TopLevel.GetTopLevel(view)!.FocusManager!.GetFocusedElement());

        viewModel.OpenInventoryCommand.Execute(null);
        AvaloniaTestHost.Pump();

        Assert.True(viewModel.IsOverlayOpen);
        Assert.Equal(1, focus.ModalDepth);
        Assert.True(focus.IsUiFocused);

        Border modalLayer = view.FindControl<Border>("ModalLayer")!;
        Assert.Equal(KeyboardNavigationMode.Cycle, KeyboardNavigation.GetTabNavigation(modalLayer));

        IInputElement? focused = TopLevel.GetTopLevel(view)!.FocusManager!.GetFocusedElement();
        Assert.NotNull(focused);
        Assert.True(IsDescendantOf(focused, modalLayer), "Focus must be inside the modal while it is open.");

        viewModel.CloseOverlayCommand.Execute(null);
        AvaloniaTestHost.Pump();

        Assert.False(viewModel.IsOverlayOpen);
        Assert.Equal(0, focus.ModalDepth);
        Assert.Same(chat, TopLevel.GetTopLevel(view)!.FocusManager!.GetFocusedElement());

        KeyboardNavigationMode mode = KeyboardNavigation.GetTabNavigation(modalLayer);
        Assert.NotEqual(KeyboardNavigationMode.Cycle, mode);
    });

    [Fact]
    public Task Modal_TakesSuppressionLease_EvenWhenNoTextInputIsFocused() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, navigator: out _);
        _ = Show(viewModel);
        var router = new InputRouter(focus);

        router.SetAttackPressed();
        Assert.False(router.Capture().IsEmpty);

        viewModel.OpenSettingsCommand.Execute(null);
        router.SetAttackPressed();
        Assert.True(router.Capture().IsEmpty);
        Assert.True(focus.IsUiFocused);

        viewModel.CloseOverlayCommand.Execute(null);
        Assert.False(focus.IsUiFocused);
    });

    private static GameView Show(GameViewModel viewModel)
    {
        var view = new GameView { DataContext = viewModel };
        var window = new Window { Width = 1280, Height = 720, Content = view };
        window.Show();
        AvaloniaTestHost.Pump();
        return view;
    }

    private static bool IsDescendantOf(IInputElement element, Control ancestor)
    {
        if (element is not Avalonia.Visual visual)
        {
            return false;
        }

        for (Avalonia.Visual? current = visual; current is not null; current = current.GetVisualParent())
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
