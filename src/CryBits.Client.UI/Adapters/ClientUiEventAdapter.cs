using CryBits.Client.Runtime.Events;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.ViewModels;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;
using CryBits.UI.Hud;
using System.Collections.Immutable;

namespace CryBits.Client.UI.Adapters;

/// <summary>
/// Binds the client runtime's event stream and replica to the typed HUD state.
/// </summary>
/// <remarks>
/// <para>
/// The adapter is the only type in the UI that reads <see cref="ClientEvent"/>. It drains one cursor,
/// converts each fact into a chat line or a toast, and rebuilds a <see cref="HudViewState"/> from the
/// replica. The screen above it sees typed values only (ADR-044).
/// </para>
/// <para>
/// <b>Replica reset.</b> A keyframe replaced the live set, so the per-entity map built from earlier spawn
/// events is stale by definition. On <see cref="ClientEventKind.ReplicaReset"/> the adapter clears the map
/// and rebuilds it from <see cref="IClientUiReplicaSource.ReadEntities"/>, which by the time the event is
/// drained already holds the new set. It never carries an entity across the reset.
/// </para>
/// <para>
/// The adapter allocates only when the chat history or the notification list grows; the entity buffer and
/// the chat ring are reused between drains. It is single-threaded, like the stream it reads.
/// </para>
/// </remarks>
public sealed class ClientUiEventAdapter : IClientUiEventSource
{
    private readonly IClientUiReplicaSource _replica;
    private readonly IItemLabelResolver _labels;
    private readonly ClientEventReader _reader;
    private readonly List<ClientUiEntity> _entityBuffer = [];
    private readonly Dictionary<EntityKey, ClientUiEntity> _entities = [];
    private readonly List<HudChatLine> _chat = [];
    private readonly List<UiNotification> _notifications = [];
    private readonly int _chatLimit;
    private long _chatSequence;
    private int _unreadChat;
    private bool _rebuildRequired;
    private bool _chatDirty;
    private long _replicaResetCount;
    private string _targetName = string.Empty;
    private ImmutableArray<HudChatLine> _chatSnapshot = [];
    private ImmutableArray<HudHotbarSlot> _hotbarSnapshot = [];
    private InventoryView? _hotbarInventory;
    private bool _hotbarInitialized;

    /// <summary>Creates the adapter and subscribes to the stream.</summary>
    /// <param name="events">The runtime event stream.</param>
    /// <param name="replica">The replica view.</param>
    /// <param name="labels">The item-label resolver.</param>
    /// <param name="options">The UI options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public ClientUiEventAdapter(
        ClientEventStream events,
        IClientUiReplicaSource replica,
        IItemLabelResolver labels,
        ClientUiOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(replica);
        ArgumentNullException.ThrowIfNull(labels);

        _replica = replica;
        _labels = labels;
        _chatLimit = Math.Max(1, (options ?? new ClientUiOptions()).ChatHistoryLimit);
        _reader = events.Subscribe();
        ViewState = HudViewState.Empty;
    }

    /// <inheritdoc />
    public HudViewState ViewState { get; private set; }

    /// <inheritdoc />
    public InventoryView? LocalInventory { get; private set; }

    /// <summary>The number of events the reader dropped because it fell behind.</summary>
    public long DroppedEvents => _reader.DroppedEvents;

    /// <summary>The number of keyframes that rebuilt the entity map.</summary>
    /// <remarks>
    /// A reset is a diagnostic fact, not a player-facing message: resynchronization is expected on a zone
    /// change or a lost packet, so it does not raise a toast.
    /// </remarks>
    public long ReplicaResetCount => _replicaResetCount;

    /// <summary>Sets the selected target's display name.</summary>
    /// <param name="name">The target name, or empty to clear the selection.</param>
    public void SetTarget(string name) => _targetName = name ?? string.Empty;

    /// <inheritdoc />
    public ImmutableArray<UiNotification> Drain()
    {
        _notifications.Clear();

        // The replica is authoritative and already holds the changes the queued events describe, so it is
        // refreshed before the events are read: a chat line for an entity spawned in this batch resolves
        // its display name from the current replica, not from the previous frame's map.
        RebuildEntities();

        while (_reader.TryRead(out ClientEvent clientEvent))
        {
            Apply(clientEvent);
        }

        if (_rebuildRequired)
        {
            // A keyframe replaced the live set inside this batch. The replica already holds the new set,
            // so the projection is rebuilt from it before the state is published.
            _rebuildRequired = false;
            RebuildEntities();
        }

        LocalInventory = _replica.ReadLocalInventory();
        ViewState = BuildViewState();

        return [.. _notifications];
    }

    /// <inheritdoc />
    public void MarkChatRead() => _unreadChat = 0;

    private void Apply(in ClientEvent clientEvent)
    {
        switch (clientEvent.Kind)
        {
            case ClientEventKind.ReplicaReset:
                // The keyframe replaced the live set; every entity derived from the old one is stale. The
                // rebuild below replaces the map from the replica, which already holds the new set. This is a
                // diagnostic counter, not a player-visible toast: a resync must not look like an event.
                _rebuildRequired = true;
                _replicaResetCount++;
                break;

            case ClientEventKind.Chat:
                AppendChat(clientEvent);
                break;

            case ClientEventKind.Damage:
                Notify(
                    UiNotificationKind.Damage,
                    UiStrings.Damage(clientEvent.Amount, clientEvent.Detail != 0),
                    ToastSeverity.Info);
                break;

            case ClientEventKind.EntityDied:
                if (clientEvent.Subject == _replica.LocalPlayerKey)
                {
                    Notify(UiNotificationKind.Death, UiStrings.YouDied, ToastSeverity.Error);
                }

                break;

            case ClientEventKind.LevelUp:
                if (clientEvent.Subject == _replica.LocalPlayerKey)
                {
                    Notify(UiNotificationKind.LevelUp, UiStrings.LevelUp(clientEvent.Amount), ToastSeverity.Success);
                }

                break;

            case ClientEventKind.CommandRejected:
                Notify(
                    UiNotificationKind.CommandRejected,
                    UiStrings.CommandRejected(((CommandRejectionReason)clientEvent.Detail).ToString()),
                    ToastSeverity.Warning);
                break;

            case ClientEventKind.Shop:
                Notify(
                    UiNotificationKind.Shop,
                    UiStrings.ShopTransaction(clientEvent.Amount, clientEvent.Price),
                    ToastSeverity.Success);
                break;

            case ClientEventKind.Party:
                Notify(
                    UiNotificationKind.Party,
                    UiStrings.PartyChange(((PartyChangeKind)clientEvent.Detail).ToString()),
                    ToastSeverity.Info);
                break;

            case ClientEventKind.Trade:
                Notify(UiNotificationKind.Trade, UiStrings.TradeCompleted(), ToastSeverity.Success);
                break;

            case ClientEventKind.EntitySpawned:
            case ClientEventKind.EntityDespawned:
            case ClientEventKind.EntityMoved:
            default:
                // Snapshot-sourced facts change the replica; rebuilding the projection below is enough.
                break;
        }
    }

    private void AppendChat(in ClientEvent clientEvent)
    {
        _chat.Add(new HudChatLine(
            _chatSequence++,
            (HudChatChannel)(byte)clientEvent.Channel,
            ResolveName(clientEvent.Subject),
            clientEvent.Message ?? string.Empty));

        if (_chat.Count > _chatLimit)
        {
            _chat.RemoveRange(0, _chat.Count - _chatLimit);
        }

        _chatDirty = true;
        _unreadChat++;
    }

    private string ResolveName(EntityKey key) =>
        !key.IsEmpty && _entities.TryGetValue(key, out ClientUiEntity entity)
            ? entity.Name
            : string.Empty;

    private void RebuildEntities()
    {
        _replica.ReadEntities(_entityBuffer);
        _entities.Clear();
        foreach (ClientUiEntity entity in _entityBuffer)
        {
            _entities[entity.Key] = entity;
        }
    }

    private HudViewState BuildViewState()
    {
        _entities.TryGetValue(_replica.LocalPlayerKey, out ClientUiEntity local);

        if (_chatDirty)
        {
            _chatSnapshot = [.. _chat];
            _chatDirty = false;
        }

        var candidate = new HudViewState
        {
            PlayerName = _replica.LocalPlayerName,
            Level = _replica.LocalPlayerLevel,
            Vitals = new HudVitals(local.Hp, local.Mp, local.MaxHp, local.MaxMp),
            ExperiencePermille = Math.Clamp(_replica.ExperiencePermille, 0, 1000),
            IsAlive = local.IsAlive || _replica.LocalPlayerKey.IsEmpty,
            TargetName = _targetName,
            UnreadChatCount = _unreadChat,
            Hotbar = BuildHotbar(),
            Chat = _chatSnapshot,
        };

        // Returning the previous instance for an idle frame keeps the chat array and the bound state stable,
        // so the screen's SetProperty comparison skips the notification and the HUD does not relayout.
        return candidate.ContentEquals(ViewState) ? ViewState : candidate;
    }

    private ImmutableArray<HudHotbarSlot> BuildHotbar()
    {
        InventoryView? inventory = LocalInventory;
        if (_hotbarInitialized && ReferenceEquals(inventory, _hotbarInventory))
        {
            return _hotbarSnapshot;
        }

        _hotbarInitialized = true;
        _hotbarInventory = inventory;
        _hotbarSnapshot = BuildHotbarCore(inventory);
        return _hotbarSnapshot;
    }

    private ImmutableArray<HudHotbarSlot> BuildHotbarCore(InventoryView? inventory)
    {
        if (inventory is null)
        {
            return [];
        }

        int count = Math.Min(inventory.Slots.Length, HudLimits.HotbarSlotCount);
        var builder = ImmutableArray.CreateBuilder<HudHotbarSlot>(count);
        for (var index = 0; index < count; index++)
        {
            InventorySlotView slot = inventory[index];
            builder.Add(slot.IsEmpty
                ? new HudHotbarSlot(index, ContentId<ItemDefinition>.Empty, string.Empty, 0)
                : new HudHotbarSlot(index, slot.Item, _labels.Resolve(slot.Item), slot.Amount));
        }

        return builder.MoveToImmutable();
    }

    private void Notify(UiNotificationKind kind, string message, ToastSeverity severity) =>
        _notifications.Add(new UiNotification(kind, message, severity));
}
