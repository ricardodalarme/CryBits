using CryBits.Client.Runtime.Events;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Theme;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.Views.Controls;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;
using CryBits.UI.Hud;
using CryBits.UI.Theme;
using System.Collections.Immutable;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// A session port that records calls and returns configured outcomes.
/// </summary>
internal sealed class RecordingSessionCommands : IClientSessionCommands
{
    /// <summary>The login outcome.</summary>
    public ClientCommandResult LoginResult { get; set; } = ClientCommandResult.Ok();

    /// <summary>The character list outcome.</summary>
    public CharacterListResult ListResult { get; set; } = CharacterListResult.Ok([]);

    /// <summary>The create outcome.</summary>
    public ClientCommandResult CreateResult { get; set; } = ClientCommandResult.Ok();

    /// <summary>The delete outcome.</summary>
    public ClientCommandResult DeleteResult { get; set; } = ClientCommandResult.Ok();

    /// <summary>The select outcome.</summary>
    public ClientCommandResult SelectResult { get; set; } = ClientCommandResult.Ok();

    /// <summary>The chat outcome.</summary>
    public ClientCommandResult ChatResult { get; set; } = ClientCommandResult.Ok();

    /// <summary>The reconnect outcome.</summary>
    public ClientCommandResult ReconnectResult { get; set; } = ClientCommandResult.Ok();

    /// <summary>The last username sent.</summary>
    public string? LastUsername { get; private set; }

    /// <summary>The last password sent, captured only to prove what the view model passed.</summary>
    public string? LastPassword { get; private set; }

    /// <summary>The last character name or id sent.</summary>
    public string? LastCharacter { get; private set; }

    /// <summary>The last chat message sent.</summary>
    public string? LastChatMessage { get; private set; }

    /// <summary>The number of list calls.</summary>
    public int ListCount { get; private set; }

    /// <summary>The number of disconnect calls.</summary>
    public int DisconnectCount { get; private set; }

    /// <inheritdoc />
    public Task<ClientCommandResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        LastUsername = username;
        LastPassword = password;
        return Task.FromResult(LoginResult);
    }

    /// <inheritdoc />
    public Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default)
    {
        ListCount++;
        return Task.FromResult(ListResult);
    }

    /// <inheritdoc />
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        LastCharacter = name;
        return Task.FromResult(CreateResult);
    }

    /// <inheritdoc />
    public Task<ClientCommandResult> DeleteCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default)
    {
        LastCharacter = characterId;
        return Task.FromResult(DeleteResult);
    }

    /// <inheritdoc />
    public Task<ClientCommandResult> SelectCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default)
    {
        LastCharacter = characterId;
        return Task.FromResult(SelectResult);
    }

    /// <inheritdoc />
    public Task<ClientCommandResult> SendChatAsync(
        string message,
        CancellationToken cancellationToken = default)
    {
        LastChatMessage = message;
        return Task.FromResult(ChatResult);
    }

    /// <inheritdoc />
    public Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ReconnectResult);

    /// <inheritdoc />
    public Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        DisconnectCount++;
        return Task.FromResult(ClientCommandResult.Ok());
    }
}

/// <summary>
/// A navigator that records navigation.
/// </summary>
internal sealed class RecordingNavigator : IScreenNavigator
{
    /// <summary>The number of login navigations.</summary>
    public int LoginCount { get; private set; }

    /// <summary>The number of character select navigations.</summary>
    public int CharacterSelectCount { get; private set; }

    /// <summary>The number of game navigations.</summary>
    public int GameCount { get; private set; }

    /// <inheritdoc />
    public Task ShowLoginAsync()
    {
        LoginCount++;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ShowCharacterSelectAsync()
    {
        CharacterSelectCount++;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ShowGameAsync()
    {
        GameCount++;
        return Task.CompletedTask;
    }
}

/// <summary>
/// An item-label resolver with a fixed label.
/// </summary>
internal sealed class FixedItemLabels : IItemLabelResolver
{
    /// <summary>The label returned for every item.</summary>
    public string Label { get; set; } = "Potion";

    /// <inheritdoc />
    public string Resolve(ContentId<ItemDefinition> item) => item.IsEmpty ? string.Empty : Label;
}

/// <summary>
/// A replica source over a mutable entity list.
/// </summary>
internal sealed class FakeReplicaSource : IClientUiReplicaSource
{
    /// <summary>The local player key.</summary>
    public EntityKey LocalPlayerKey { get; set; }

    /// <inheritdoc />
    public string LocalPlayerName { get; set; } = "Aria";

    /// <inheritdoc />
    public int LocalPlayerLevel { get; set; } = 7;

    /// <inheritdoc />
    public int ExperiencePermille { get; set; } = 500;

    /// <summary>The entities the replica exposes.</summary>
    public List<ClientUiEntity> Entities { get; } = [];

    /// <summary>The local inventory.</summary>
    public InventoryView? Inventory { get; set; }

    /// <inheritdoc />
    public void ReadEntities(List<ClientUiEntity> destination)
    {
        destination.Clear();
        destination.AddRange(Entities);
    }

    /// <inheritdoc />
    public InventoryView? ReadLocalInventory() => Inventory;
}

/// <summary>
/// A frame ticker the test drives explicitly.
/// </summary>
internal sealed class RecordingFrameTicker : IGameFrameTicker
{
    /// <summary>The callback the game view registered.</summary>
    public Action? Callback { get; private set; }

    /// <inheritdoc />
    public bool IsRunning { get; private set; }

    /// <summary>The number of start calls.</summary>
    public int StartCount { get; private set; }

    /// <summary>The number of stop calls.</summary>
    public int StopCount { get; private set; }

    /// <inheritdoc />
    public void Start(Action onFrame)
    {
        Callback = onFrame;
        IsRunning = true;
        StartCount++;
    }

    /// <inheritdoc />
    public void Stop()
    {
        Callback = null;
        IsRunning = false;
        StopCount++;
    }

    /// <summary>Invokes the registered frame callback once.</summary>
    public void Tick() => Callback?.Invoke();
}

/// <summary>
/// Builds fresh game screens for a test.
/// </summary>
internal static class TestGame
{
    /// <summary>Creates a game screen with fresh collaborators.</summary>
    /// <param name="commands">The session port that records calls.</param>
    /// <param name="focus">The focus coordinator the runtime router would read.</param>
    /// <param name="host">The viewport host that receives the control lifecycle.</param>
    /// <param name="navigator">The navigator that records navigation.</param>
    /// <param name="events">The event source, or <see langword="null"/> for an empty one.</param>
    /// <param name="labels">The label resolver, or <see langword="null"/> for a fixed one.</param>
    /// <param name="frameTicker">The frame driver, or <see langword="null"/> for the host-driven default.</param>
    /// <returns>The game screen.</returns>
    public static GameViewModel Create(
        out RecordingSessionCommands commands,
        out IUiFocusCoordinator focus,
        out PlaceholderGameViewportHost host,
        out RecordingNavigator navigator,
        IClientUiEventSource? events = null,
        IItemLabelResolver? labels = null,
        IGameFrameTicker? frameTicker = null)
    {
        commands = new RecordingSessionCommands();
        var coordinator = new UiFocusCoordinator();
        focus = coordinator;
        host = new PlaceholderGameViewportHost();
        navigator = new RecordingNavigator();

        var binder = new HudBinder(
            new HudRuntime(HudDocuments.Classic),
            UiThemes.Dark,
            HudElementIds.RequiredForGameScreen);

        var viewModel = new GameViewModel(
            binder,
            events ?? EmptyClientUiEventSource.Instance,
            coordinator,
            navigator,
            commands,
            new OverlayViewModelFactory(new AvaloniaShellAppearance(UiThemes.Dark)),
            labels ?? new FixedItemLabels(),
            host,
            frameTicker);

        return viewModel;
    }

    /// <summary>Builds a replica entity.</summary>
    /// <param name="key">The entity key.</param>
    /// <param name="name">The display name.</param>
    /// <param name="hp">The current health.</param>
    /// <param name="maxHp">The maximum health.</param>
    /// <returns>The entity projection.</returns>
    public static ClientUiEntity Entity(EntityKey key, string name, int hp = 90, int maxHp = 100) =>
        new(key, name, hp, maxHp, 20, 40, hp > 0, default);

    /// <summary>Creates a hotbar inventory with one item in slot zero.</summary>
    /// <returns>The inventory view.</returns>
    public static InventoryView InventoryWithOneItem()
    {
        ImmutableArray<InventorySlotView> slots =
        [
            new(new ContentId<ItemDefinition>(new Guid(3, 0, 0, [0, 0, 0, 0, 0, 0, 0, 3])), 3),
            InventorySlotView.Empty,
        ];

        return new InventoryView(slots);
    }
}
