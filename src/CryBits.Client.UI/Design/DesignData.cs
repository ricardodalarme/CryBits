using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Theme;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.ViewModels.Overlays;
using CryBits.Client.UI.Views.Controls;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;
using CryBits.UI.Hud;
using CryBits.UI.Theme;
using System.Collections.Immutable;

namespace CryBits.Client.UI.Design;

/// <summary>
/// Design-time view models and data for the Avalonia previewer and the headless screen tests.
/// </summary>
/// <remarks>
/// Every screen is constructible without a container, a socket, or a content revision. The design data is
/// deterministic, so a preview and a test show the same rows and the same HUD values.
/// </remarks>
public static class DesignData
{
    private static readonly HudBinder DesignBinder = new(
        new HudRuntime(HudDocuments.Classic),
        UiThemes.Dark,
        HudElementIds.RequiredForGameScreen,
        HudTextFallback.Resolve);

    private static readonly IItemLabelResolver Labels = new DesignItemLabelResolver();
    private static readonly IShellAppearance Appearance = new AvaloniaShellAppearance(UiThemes.Dark);
    private static readonly IClientSessionCommands Commands = new DesignClientSessionCommands();
    private static readonly IScreenNavigator Navigator = new DesignScreenNavigator();

    /// <summary>The login screen design view model.</summary>
    public static LoginViewModel Login { get; } = new(Commands, Navigator);

    /// <summary>The character select design view model.</summary>
    public static CharacterSelectViewModel CharacterSelect { get; } = CreateCharacterSelect();

    /// <summary>The game screen design view model.</summary>
    public static GameViewModel Game { get; } = CreateGame();

    /// <summary>The inventory overlay design view model.</summary>
    public static InventoryOverlayViewModel Inventory { get; } = CreateInventory();

    /// <summary>The shop overlay design view model.</summary>
    public static ShopOverlayViewModel Shop { get; } = CreateShop();

    /// <summary>The party overlay design view model.</summary>
    public static PartyOverlayViewModel Party { get; } = CreateParty();

    /// <summary>The trade overlay design view model.</summary>
    public static TradeOverlayViewModel Trade { get; } = CreateTrade();

    /// <summary>The settings overlay design view model.</summary>
    public static SettingsOverlayViewModel Settings { get; } = new(Appearance);

    private static CharacterSelectViewModel CreateCharacterSelect()
    {
        var viewModel = new CharacterSelectViewModel(Commands, Navigator);

        // The design commands complete synchronously, so this does not block a dispatcher.
        viewModel.LoadAsync().GetAwaiter().GetResult();
        viewModel.SelectedCharacter = viewModel.Characters.FirstOrDefault();
        return viewModel;
    }

    private static GameViewModel CreateGame()
    {
        var viewModel = new GameViewModel(
            DesignBinder,
            new DesignGameEventSource(),
            new UiFocusCoordinator(),
            Navigator,
            Commands,
            new OverlayViewModelFactory(Appearance),
            Labels,
            new PlaceholderGameViewportHost());

        viewModel.Pump();
        return viewModel;
    }

    private static InventoryOverlayViewModel CreateInventory()
    {
        var viewModel = new InventoryOverlayViewModel();
        viewModel.Load(DesignInventoryShared.Instance, Labels);
        return viewModel;
    }

    private static ShopOverlayViewModel CreateShop()
    {
        var viewModel = new ShopOverlayViewModel();
        viewModel.Offers.Add(new ShopOfferViewModel("Health Potion", 25, 12));
        viewModel.Offers.Add(new ShopOfferViewModel("Mana Potion", 30, 8));
        viewModel.Offers.Add(new ShopOfferViewModel("Iron Sword", 120, 1));
        return viewModel;
    }

    private static PartyOverlayViewModel CreateParty()
    {
        var viewModel = new PartyOverlayViewModel();
        viewModel.Members.Add(new PartyMemberViewModel("Aria", 12, 820, IsLeader: true));
        viewModel.Members.Add(new PartyMemberViewModel("Bram", 11, 640, IsLeader: false));
        viewModel.Members.Add(new PartyMemberViewModel("Cyra", 13, 1000, IsLeader: false));
        return viewModel;
    }

    private static TradeOverlayViewModel CreateTrade() => new()
    {
        PartnerName = "Bram",
        MyOffer = "Iron Sword, 50 gold",
        TheirOffer = "Health Potion x3",
    };
}

/// <summary>
/// The design item labels.
/// </summary>
internal sealed class DesignItemLabelResolver : IItemLabelResolver
{
    /// <inheritdoc />
    public string Resolve(ContentId<ItemDefinition> item)
    {
        if (item.IsEmpty)
        {
            return string.Empty;
        }

        return item.Value.ToByteArray()[0] switch
        {
            var first when first % 3 == 0 => "Health Potion",
            var first when first % 3 == 1 => "Mana Potion",
            _ => "Iron Sword",
        };
    }
}

/// <summary>
/// The design session: succeeds immediately with a fixed character list.
/// </summary>
internal sealed class DesignClientSessionCommands : IClientSessionCommands
{
    /// <inheritdoc />
    public Task<ClientCommandResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());

    /// <inheritdoc />
    public Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(CharacterListResult.Ok(
        [
            new CharacterSummary("c1", "Aria", 12, "Warrior"),
            new CharacterSummary("c2", "Bram", 11, "Ranger"),
            new CharacterSummary("c3", "Cyra", 13, "Mage"),
        ]));

    /// <inheritdoc />
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());

    /// <inheritdoc />
    public Task<ClientCommandResult> DeleteCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());

    /// <inheritdoc />
    public Task<ClientCommandResult> SelectCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());

    /// <inheritdoc />
    public Task<ClientCommandResult> SendChatAsync(
        string message,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());

    /// <inheritdoc />
    public Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());

    /// <inheritdoc />
    public Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ClientCommandResult.Ok());
}

/// <summary>
/// The design navigator: navigation is a no-op because there is no shell in the previewer.
/// </summary>
internal sealed class DesignScreenNavigator : IScreenNavigator
{
    /// <inheritdoc />
    public Task ShowLoginAsync() => Task.CompletedTask;

    /// <inheritdoc />
    public Task ShowCharacterSelectAsync() => Task.CompletedTask;

    /// <inheritdoc />
    public Task ShowGameAsync() => Task.CompletedTask;
}

/// <summary>
/// The design event source: a populated HUD and inventory with no session.
/// </summary>
internal sealed class DesignGameEventSource : IClientUiEventSource
{
    private readonly InventoryView _inventory = DesignInventoryShared.Instance;

    /// <inheritdoc />
    public HudViewState ViewState { get; } = new()
    {
        PlayerName = "Aria",
        Level = 12,
        Vitals = new HudVitals(820, 410, 1000, 600),
        ExperiencePermille = 640,
        IsAlive = true,
        TargetName = "Rat",
        UnreadChatCount = 0,
        Hotbar =
        [
            new HudHotbarSlot(0, new ContentId<ItemDefinition>(new Guid(1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), "Health Potion", 3),
            new HudHotbarSlot(1, new ContentId<ItemDefinition>(new Guid(2, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), "Mana Potion", 1),
            new HudHotbarSlot(2, new ContentId<ItemDefinition>(new Guid(3, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), "Iron Sword", 1),
        ],
        Chat =
        [
            new HudChatLine(0, HudChatChannel.System, string.Empty, "Welcome to CryBits."),
            new HudChatLine(1, HudChatChannel.Local, "Bram", "Meet me at the gate."),
            new HudChatLine(2, HudChatChannel.Global, "Cyra", "Selling health potions."),
        ],
    };

    /// <inheritdoc />
    public InventoryView? LocalInventory => _inventory;

    /// <inheritdoc />
    public ImmutableArray<UiNotification> Drain() => [];

    /// <inheritdoc />
    public void SetTarget(string name)
    {
        _ = name;
    }

    /// <inheritdoc />
    public void MarkChatRead()
    {
    }
}

/// <summary>
/// The shared design inventory.
/// </summary>
internal static class DesignInventoryShared
{
    /// <summary>The design inventory.</summary>
    internal static readonly InventoryView Instance = Create();

    private static InventoryView Create()
    {
        ImmutableArray<InventorySlotView> slots =
        [
            new(new ContentId<ItemDefinition>(new Guid(1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), 3),
            new(new ContentId<ItemDefinition>(new Guid(2, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), 1),
            new(new ContentId<ItemDefinition>(new Guid(3, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), 12),
            InventorySlotView.Empty,
            InventorySlotView.Empty,
        ];

        return new InventoryView(slots);
    }
}
