using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.UI.Hud;
using System.Collections.Immutable;

namespace CryBits.Client.UI.Adapters;

/// <summary>
/// One entity as the UI needs it: identity, display name, vitals, and liveness.
/// </summary>
/// <remarks>
/// The type is a UI-owned projection of <see cref="ReplicaEntity"/>. It carries only what a HUD or an
/// overlay renders, so a screen never reads a presentation class directly and a test can build a replica
/// source without a protocol snapshot.
/// </remarks>
/// <param name="Key">The durable entity identity.</param>
/// <param name="Name">The display name, or empty when the client cannot resolve one.</param>
/// <param name="Hp">The current health.</param>
/// <param name="MaxHp">The maximum health.</param>
/// <param name="Mp">The current mana.</param>
/// <param name="MaxMp">The maximum mana.</param>
/// <param name="IsAlive">Whether the entity has health left.</param>
/// <param name="Tile">The authoritative tile.</param>
public readonly record struct ClientUiEntity(
    EntityKey Key,
    string Name,
    int Hp,
    int MaxHp,
    int Mp,
    int MaxMp,
    bool IsAlive,
    TilePosition Tile);

/// <summary>
/// The local player's identity as the client host resolved it after character select.
/// </summary>
/// <remarks>
/// The replica has no name or level component, so the host supplies them here. The properties are a
/// mutable hand-off object the host owns; the UI only reads it while building a view state.
/// </remarks>
public sealed class ClientUiLocalPlayer
{
    /// <summary>The local player's durable identity, or <see cref="EntityKey.Empty"/> before placement.</summary>
    public EntityKey Key { get; set; }

    /// <summary>The local player's display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The local player's level.</summary>
    public int Level { get; set; } = 1;

    /// <summary>The local player's experience fill in <c>0..1000</c>.</summary>
    public int ExperiencePermille { get; set; }
}

/// <summary>
/// The read-only replica view the UI event adapter consumes.
/// </summary>
/// <remarks>
/// The port is deliberately narrow: an entity list, the local inventory, and the local player's identity.
/// <c>ReplicaWorldSource</c> wraps the real <see cref="ReplicaWorld"/>; a test wraps a fixed list. The
/// adapter never mutates the replica.
/// </remarks>
public interface IClientUiReplicaSource
{
    /// <summary>The local player's durable identity, or <see cref="EntityKey.Empty"/> before placement.</summary>
    EntityKey LocalPlayerKey { get; }

    /// <summary>The local player's display name.</summary>
    string LocalPlayerName { get; }

    /// <summary>The local player's level.</summary>
    int LocalPlayerLevel { get; }

    /// <summary>The local player's experience fill in <c>0..1000</c>.</summary>
    int ExperiencePermille { get; }

    /// <summary>Copies every renderable entity into the destination, replacing its contents.</summary>
    /// <param name="destination">The buffer to fill; it is cleared first.</param>
    void ReadEntities(List<ClientUiEntity> destination);

    /// <summary>Reads the local player's replicated inventory, or <see langword="null"/> when none is replicated.</summary>
    /// <returns>The inventory view.</returns>
    InventoryView? ReadLocalInventory();
}

/// <summary>
/// Wraps a live <see cref="ReplicaWorld"/> as the UI's replica source.
/// </summary>
/// <remarks>
/// This is a read-only adapter, not a second replica: it projects the runtime's replica into UI-owned
/// values on demand and never keeps a per-entity cache. The adapter rebuilds that cache on
/// <see cref="CryBits.Client.Runtime.Events.ClientEventKind.ReplicaReset"/>.
/// </remarks>
public sealed class ReplicaWorldSource : IClientUiReplicaSource
{
    private readonly ReplicaWorld _world;
    private readonly ClientUiLocalPlayer _localPlayer;

    /// <summary>Creates the adapter.</summary>
    /// <param name="world">The runtime replica.</param>
    /// <param name="localPlayer">The host-owned local player identity.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public ReplicaWorldSource(ReplicaWorld world, ClientUiLocalPlayer localPlayer)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(localPlayer);

        _world = world;
        _localPlayer = localPlayer;
    }

    /// <inheritdoc />
    public EntityKey LocalPlayerKey => _localPlayer.Key;

    /// <inheritdoc />
    public string LocalPlayerName => _localPlayer.Name;

    /// <inheritdoc />
    public int LocalPlayerLevel => _localPlayer.Level;

    /// <inheritdoc />
    public int ExperiencePermille => _localPlayer.ExperiencePermille;

    /// <inheritdoc />
    public void ReadEntities(List<ClientUiEntity> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        destination.Clear();
        foreach (ReplicaEntity entity in _world.Entities)
        {
            VitalsView vitals = entity.Vitals;
            bool isLocal = entity.Key == _localPlayer.Key;

            destination.Add(new ClientUiEntity(
                entity.Key,
                isLocal ? _localPlayer.Name : string.Empty,
                vitals.Hp,
                vitals.MaxHp,
                vitals.Mp,
                vitals.MaxMp,
                vitals.Hp > 0,
                entity.Position.Tile));
        }
    }

    /// <inheritdoc />
    public InventoryView? ReadLocalInventory() =>
        _localPlayer.Key.IsEmpty || !_world.TryGet(_localPlayer.Key, out ReplicaEntity? entity)
            ? null
            : entity.Inventory;
}

/// <summary>
/// What a notification is about.
/// </summary>
public enum UiNotificationKind : byte
{
    /// <summary>Damage was dealt.</summary>
    Damage = 0,

    /// <summary>An entity died.</summary>
    Death = 1,

    /// <summary>A level was gained.</summary>
    LevelUp = 2,

    /// <summary>The server rejected a command.</summary>
    CommandRejected = 3,

    /// <summary>A shop transaction completed.</summary>
    Shop = 4,

    /// <summary>Party membership changed.</summary>
    Party = 5,

    /// <summary>A trade completed.</summary>
    Trade = 6,

    /// <summary>
    /// Reserved for a keyframe rebuild. The adapter counts resets in
    /// <see cref="ClientUiEventAdapter.ReplicaResetCount"/> and never raises a toast, because a resync is
    /// expected and must not look like an event.
    /// </summary>
    ReplicaReset = 7,
}

/// <summary>
/// One pending notification for the game screen to show as a toast.
/// </summary>
/// <param name="Kind">What the notification is about.</param>
/// <param name="Message">The player-safe message.</param>
/// <param name="Severity">How the toast is styled.</param>
public readonly record struct UiNotification(
    UiNotificationKind Kind,
    string Message,
    CryBits.Client.UI.ViewModels.ToastSeverity Severity);

/// <summary>
/// The typed client-event surface the game screen binds to.
/// </summary>
/// <remarks>
/// This is the ADR-044 boundary expressed as an interface: the screen drains typed notifications and reads
/// an immutable HUD state. It never sees a <c>ClientEvent</c>, a protocol type, or a simulation type, which
/// also makes the game screen testable without a transport.
/// </remarks>
public interface IClientUiEventSource
{
    /// <summary>The latest bound view state.</summary>
    HudViewState ViewState { get; }

    /// <summary>The local player's replicated inventory, or <see langword="null"/>.</summary>
    InventoryView? LocalInventory { get; }

    /// <summary>Consumes the events published since the last drain.</summary>
    /// <returns>The notifications produced by this batch.</returns>
    ImmutableArray<UiNotification> Drain();

    /// <summary>Sets the selected target's display name.</summary>
    /// <param name="name">The target name, or empty to clear the selection.</param>
    void SetTarget(string name);

    /// <summary>Clears the unread chat count.</summary>
    void MarkChatRead();
}

/// <summary>
/// The event source used before a live session exists.
/// </summary>
/// <remarks>
/// It keeps the game screen and the settings overlay usable in a design-time preview and in a headless
/// test: there is a document, a theme, and a view state, but no world and no connection.
/// </remarks>
public sealed class EmptyClientUiEventSource : IClientUiEventSource
{
    /// <summary>The shared empty source.</summary>
    public static readonly EmptyClientUiEventSource Instance = new();

    /// <inheritdoc />
    public HudViewState ViewState => HudViewState.Empty;

    /// <inheritdoc />
    public InventoryView? LocalInventory => null;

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
