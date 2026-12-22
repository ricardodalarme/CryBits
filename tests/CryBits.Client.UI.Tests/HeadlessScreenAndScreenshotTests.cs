using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CryBits.Client.Runtime.Events;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Design;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.Client.UI.Views;
using CryBits.Client.UI.Views.Controls;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;
using CryBits.UI.Hud;
using CryBits.UI.Theme;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// Headless coverage of every screen and modal, focus ownership, HUD resolution, replica resets, and
/// screenshot smoke at two window sizes and DPI scales.
/// </summary>
public sealed class HeadlessScreenAndScreenshotTests
{
    [Theory]
    [InlineData(1280.0, 720.0, 1.0)]
    [InlineData(1920.0, 1080.0, 1.5)]
    public Task Game_screen_and_hud_capture_at_two_sizes_and_scales(double width, double height, double scale) =>
        AvaloniaTestHost.Run(() =>
        {
            GameViewModel viewModel = TestGame.Create(out _, out _, out _, out _);
            var view = new GameView { DataContext = viewModel };
            var window = new Window { Width = width, Height = height, Content = view };
            var closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                window.Show();
                window.SetRenderScaling(scale);
                AvaloniaTestHost.Pump();

                Assert.Equal(scale, window.RenderScaling, precision: 3);

                WriteableBitmap? frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                Assert.True(frame!.PixelSize.Width > 0, "the headless frame was empty");
                Assert.True(frame.PixelSize.Height > 0, "the headless frame was empty");
                Assert.True(
                    frame.PixelSize.Width >= (int)(width * scale),
                    FormattableString.Invariant(
                        $"frame width {frame.PixelSize.Width} is smaller than {width} at scale {scale}"));

                HudControl hud = view.FindControl<HudControl>("Hud")!;
                Assert.NotNull(hud);
                Assert.True(hud.Bounds.Width > 0);
                Assert.True(hud.Bounds.Height > 0);

                foreach (HudElementId id in HudElementIds.RequiredForGameScreen)
                {
                    Assert.True(hud.TryGetElementControl(id, out Control? control), id.Value);
                    Assert.NotNull(control);
                    Assert.True(control!.Bounds.Width > 0, id.Value + " had no width");
                    Assert.True(control.Bounds.Height > 0, id.Value + " had no height");

                    HudBounds bounds = hud.Frame.Get(id).Bounds;
                    Assert.InRange(bounds.X, 0, hud.Frame.Viewport.Width);
                    Assert.InRange(bounds.Y, 0, hud.Frame.Viewport.Height);
                }
            }
            finally
            {
                window.Close();
                AvaloniaTestHost.Pump();
            }

            Assert.True(closed);
            Assert.False(window.IsVisible);
        });

    [Fact]
    public Task Every_overlay_opens_closes_and_restores_focus() => AvaloniaTestHost.Run(() =>
    {
        GameViewModel viewModel = TestGame.Create(out _, out IUiFocusCoordinator focus, out _, out _);
        var view = new GameView { DataContext = viewModel };
        var window = new Window { Width = 1280, Height = 720, Content = view };
        window.Show();
        AvaloniaTestHost.Pump();

        (Action<GameViewModel> Open, Type Type)[] overlays =
        [
            (static vm => vm.OpenInventoryCommand.Execute(null), typeof(InventoryOverlayViewModel)),
            (static vm => vm.OpenShopCommand.Execute(null), typeof(ShopOverlayViewModel)),
            (static vm => vm.OpenPartyCommand.Execute(null), typeof(PartyOverlayViewModel)),
            (static vm => vm.OpenTradeCommand.Execute(null), typeof(TradeOverlayViewModel)),
            (static vm => vm.OpenSettingsCommand.Execute(null), typeof(SettingsOverlayViewModel)),
        ];

        try
        {
            TextBox chat = view.FindControl<TextBox>("ChatInput")!;
            Border modalLayer = view.FindControl<Border>("ModalLayer")!;

            foreach ((Action<GameViewModel> open, Type expected) in overlays)
            {
                Assert.True(chat.Focus());
                AvaloniaTestHost.Pump();
                Assert.True(focus.IsTextInputFocused);

                open(viewModel);
                AvaloniaTestHost.Pump();

                Assert.True(viewModel.IsOverlayOpen);
                Assert.IsType(expected, viewModel.ActiveOverlay);
                Assert.Equal(1, focus.ModalDepth);
                Assert.True(focus.IsUiFocused);
                Assert.Equal(KeyboardNavigationMode.Cycle, KeyboardNavigation.GetTabNavigation(modalLayer));

                IInputElement? trapped = TopLevel.GetTopLevel(view)!.FocusManager!.GetFocusedElement();
                Assert.NotNull(trapped);
                Assert.True(IsDescendantOf(trapped, modalLayer), "focus escaped an open modal");

                viewModel.CloseOverlayCommand.Execute(null);
                AvaloniaTestHost.Pump();

                Assert.False(viewModel.IsOverlayOpen);
                Assert.Null(viewModel.ActiveOverlay);
                Assert.Equal(0, focus.ModalDepth);
                Assert.Same(chat, TopLevel.GetTopLevel(view)!.FocusManager!.GetFocusedElement());
                Assert.NotEqual(KeyboardNavigationMode.Cycle, KeyboardNavigation.GetTabNavigation(modalLayer));
            }
        }
        finally
        {
            window.Close();
            AvaloniaTestHost.Pump();
        }

        Assert.False(window.IsVisible);
        Assert.Equal(0, focus.ModalDepth);
    });

    [Fact]
    public Task Shell_navigates_every_screen_and_renders_each_route() => AvaloniaTestHost.RunAsync(async () =>
    {
        AvaloniaTestHost.Pump();
        using ServiceProvider services = ClientUiComposition.Build();
        var shell = services.GetRequiredService<ShellViewModel>();
        ShellWindow window = services.GetRequiredService<ShellWindow>();
        window.Show();
        AvaloniaTestHost.Pump();

        try
        {
            ContentControl host = FindContentControl(window);
            Assert.IsType<LoginView>(host.Presenter?.Child);

            await shell.ShowCharacterSelectAsync();
            AvaloniaTestHost.Pump();
            Assert.IsType<CharacterSelectView>(host.Presenter?.Child);

            await shell.ShowGameAsync();
            AvaloniaTestHost.Pump();
            Assert.IsType<GameView>(host.Presenter?.Child);
            var gameView = (GameView)host.Presenter!.Child!;
            HudControl hud = gameView.FindControl<HudControl>("Hud")!;
            Assert.NotNull(hud);
            foreach (HudElementId id in HudElementIds.RequiredForGameScreen)
            {
                Assert.True(hud.TryGetElementControl(id, out _), id.Value);
            }

            await shell.ShowLoginAsync();
            AvaloniaTestHost.Pump();
            Assert.IsType<LoginView>(host.Presenter?.Child);
        }
        finally
        {
            window.Close();
            AvaloniaTestHost.Pump();
        }

        Assert.False(window.IsVisible);
    });

    [Fact]
    public Task Every_hud_frame_element_resolves_by_id() => AvaloniaTestHost.Run(() =>
    {
        var binder = new HudBinder(new HudRuntime(HudDocuments.Classic), UiThemes.Dark);
        var state = new HudViewState
        {
            PlayerName = "Aria",
            Level = 4,
            Vitals = new HudVitals(70, 25, 100, 50),
            Chat = [new HudChatLine(0, HudChatChannel.System, string.Empty, "Hello.")],
        };
        var hud = new HudControl { Binder = binder, ViewState = state };
        var window = new Window { Width = 1280, Height = 720, Content = hud };

        try
        {
            window.Show();
            AvaloniaTestHost.Pump();

            Assert.False(hud.Frame.Elements.IsDefaultOrEmpty);
            foreach (HudElementFrame element in hud.Frame.Elements)
            {
                if (element.Kind == HudElementKind.Container)
                {
                    continue;
                }

                Assert.True(hud.TryGetElementControl(element.Id, out Control? control), element.Id.Value);
                Assert.NotNull(control);
                if (element.IsVisible)
                {
                    Assert.True(control!.IsEffectivelyVisible, element.Id.Value);
                }
            }
        }
        finally
        {
            window.Close();
            AvaloniaTestHost.Pump();
        }
    });

    [Fact]
    public void ReplicaReset_rebuilds_the_entity_map_from_the_live_replica_world()
    {
        EntityKey first = new(new Guid("bbbbbbbb-0000-4000-8000-000000000001"));
        EntityKey second = new(new Guid("bbbbbbbb-0000-4000-8000-000000000002"));
        var world = new ReplicaWorld();
        var local = new ClientUiLocalPlayer { Key = first, Name = "Aria" };
        var source = new ReplicaWorldSource(world, local);
        var stream = new ClientEventStream();
        var adapter = new ClientUiEventAdapter(stream, source, new FixedItemLabels());

        ApplyKeyframe(world, sequence: 1, new WireEntityId(7), first);
        stream.Publish(ClientEvent.Chat(1, first, ChatChannel.Local, "before"));
        adapter.Drain();
        Assert.Equal("Aria", adapter.ViewState.Chat[^1].Sender);

        // A keyframe replaces the live set; the reset fact forces the UI map to rebuild from the replica.
        ApplyKeyframe(world, sequence: 2, new WireEntityId(8), second);
        stream.Publish(ClientEvent.ReplicaReset(2));
        adapter.Drain();
        Assert.Equal(1, adapter.ReplicaResetCount);

        stream.Publish(ClientEvent.Chat(2, first, ChatChannel.Local, "after"));
        adapter.Drain();
        Assert.Equal(string.Empty, adapter.ViewState.Chat[^1].Sender);
        Assert.False(world.TryGet(first, out _));
        Assert.True(world.TryGet(second, out _));
    }

    private static void ApplyKeyframe(ReplicaWorld world, uint sequence, WireEntityId alias, EntityKey key)
    {
        var components = new ReplicaComponentSet(
            new PositionView(new CryBits.Core.Math.TilePosition(1, 1), new CryBits.Core.Math.WorldPosition(512, 512), CryBits.Core.Math.Direction.Down),
            new VitalsView(100, 50, 100, 50),
            Appearance: null,
            Inventory: null);

        ReplicaApplyResult result = world.Apply(
            new ReplicaSnapshot(
                1,
                sequence,
                0,
                0,
                keyframe: true,
                [new ReplicaSpawn(alias, key, CryBits.Presentation.Views.EntityKind.Player, components)],
                [],
                []));
        Assert.True(result.Applied);
    }

    private static ContentControl FindContentControl(Control root)
    {
        foreach (Avalonia.Visual visual in root.GetVisualDescendants())
        {
            if (visual is ContentControl control)
            {
                return control;
            }
        }

        throw new InvalidOperationException("The shell window did not render a content host.");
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
