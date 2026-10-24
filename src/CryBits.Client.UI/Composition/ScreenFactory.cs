using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Theme;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.Client.UI.Views.Controls;
using CryBits.UI.Hud;

namespace CryBits.Client.UI.Composition;

/// <summary>
/// Creates the screen view models with their typed dependencies.
/// </summary>
/// <remarks>
/// The factory is the one place that knows every screen's constructor. It takes the navigator as a method
/// parameter, which keeps the shell and the factory acyclic and lets a test create one screen without a
/// container.
/// </remarks>
public sealed class ScreenFactory : IScreenFactory
{
    private readonly IClientSessionCommands _commands;
    private readonly HudBinder _binder;
    private readonly IClientUiEventSource _events;
    private readonly IUiFocusCoordinator _focus;
    private readonly IOverlayViewModelFactory _overlays;
    private readonly IItemLabelResolver _labels;
    private readonly IGameViewportHost _viewportHost;
    private readonly IGameFrameTicker _frameTicker;

    /// <summary>Creates the factory.</summary>
    /// <param name="commands">The session port.</param>
    /// <param name="binder">The typed HUD binder.</param>
    /// <param name="events">The typed client event source.</param>
    /// <param name="focus">The focus coordinator.</param>
    /// <param name="overlays">The overlay factory.</param>
    /// <param name="labels">The item-label resolver.</param>
    /// <param name="viewportHost">The game viewport host.</param>
    /// <param name="frameTicker">The frame driver the game view starts and stops.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public ScreenFactory(
        IClientSessionCommands commands,
        HudBinder binder,
        IClientUiEventSource events,
        IUiFocusCoordinator focus,
        IOverlayViewModelFactory overlays,
        IItemLabelResolver labels,
        IGameViewportHost viewportHost,
        IGameFrameTicker frameTicker)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(binder);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(overlays);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(viewportHost);
        ArgumentNullException.ThrowIfNull(frameTicker);

        _commands = commands;
        _binder = binder;
        _events = events;
        _focus = focus;
        _overlays = overlays;
        _labels = labels;
        _viewportHost = viewportHost;
        _frameTicker = frameTicker;
    }

    /// <inheritdoc />
    public LoginViewModel CreateLogin(IScreenNavigator navigator) => new(_commands, navigator);

    /// <inheritdoc />
    public CharacterSelectViewModel CreateCharacterSelect(IScreenNavigator navigator) =>
        new(_commands, navigator);

    /// <inheritdoc />
    public GameViewModel CreateGame(IScreenNavigator navigator) => new(
        _binder,
        _events,
        _focus,
        navigator,
        _commands,
        _overlays,
        _labels,
        _viewportHost,
        _frameTicker);
}

/// <summary>
/// Creates the overlay view models.
/// </summary>
public sealed class OverlayViewModelFactory : IOverlayViewModelFactory
{
    private readonly IShellAppearance _appearance;

    /// <summary>Creates the factory.</summary>
    /// <param name="appearance">The appearance service the settings overlay applies through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="appearance"/> is <see langword="null"/>.</exception>
    public OverlayViewModelFactory(IShellAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        _appearance = appearance;
    }

    /// <inheritdoc />
    public OverlayViewModel Create(OverlayKind kind) => kind switch
    {
        OverlayKind.Inventory => new InventoryOverlayViewModel(),
        OverlayKind.Shop => new ShopOverlayViewModel(),
        OverlayKind.Party => new PartyOverlayViewModel(),
        OverlayKind.Trade => new TradeOverlayViewModel(),
        OverlayKind.Settings => new SettingsOverlayViewModel(_appearance),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown overlay kind."),
    };
}
