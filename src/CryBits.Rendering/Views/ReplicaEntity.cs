using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Views;

/// <summary>
/// One entity in the presentation replica.
/// </summary>
/// <remarks>
/// <para>
/// The entity is view state only: it holds the decoded components a renderer and the UI read, plus a
/// bounded position history for interpolation. It is not an ECS entity, has no component storage, and
/// is never written by the simulation.
/// </para>
/// <para>
/// Identity follows the durable <see cref="Key"/>, not the alias. When a spawn re-identifies the same
/// entity under a new wire alias, the replica keeps this instance and moves it to the new alias, so the
/// UI keeps its selection, its inventory, and its interpolation history instead of seeing a despawn and
/// a spawn. A respawn in a later snapshot is a different instance; the UI must therefore re-resolve by
/// <see cref="Key"/> every frame rather than caching an instance or an alias.
/// </para>
/// <para>
/// Mutations go through the replica: <see cref="ApplySpawn"/>, <see cref="ApplyUpdate"/>, and
/// <see cref="ApplyAlias"/> are internal so a caller cannot change a view without the snapshot's
/// sequence and tick, which would corrupt the interpolation history.
/// </para>
/// </remarks>
public sealed class ReplicaEntity
{
    private readonly Dictionary<Type, object> _components = [];

    internal ReplicaEntity(WireEntityId wireId, EntityKey key, EntityKind kind)
    {
        WireId = wireId;
        Key = key;
        Kind = kind;
        Position = PositionView.Zero;
        Appearance = AppearanceView.Blank;
        PositionHistory = new SnapshotHistory<PositionView>(SnapshotHistory<PositionView>.DefaultCapacity);
    }

    /// <summary>The current session-scoped alias the snapshot stream addresses.</summary>
    /// <remarks>
    /// The alias changes when the server re-identifies the entity. Never cache it across snapshots;
    /// resolve by <see cref="Key"/> instead.
    /// </remarks>
    public WireEntityId WireId { get; private set; }

    /// <summary>The durable identity of the entity. It never changes.</summary>
    public EntityKey Key { get; }

    /// <summary>What the entity represents.</summary>
    public EntityKind Kind { get; }

    /// <summary>The latest authoritative placement.</summary>
    public PositionView Position { get; private set; }

    private static readonly ImmutableArray<QuestEntry> NoQuests = [.. new QuestEntry[CryBits.Gameplay.Shared.Quests.QuestLog.Capacity]];

    /// <summary>The health and mana pools.</summary>
    public VitalPools Vitals { get; private set; }

    /// <summary>The owner's content-defined vital pools.</summary>
    public CustomVitals CustomVitals { get; private set; }

    /// <summary>The active status effects.</summary>
    public ImmutableArray<StatusInstance> ActiveStatuses { get; private set; } = [];

    /// <summary>A player's name and class.</summary>
    public ProfileView? Profile { get; private set; }

    /// <summary>The definition of a non-player character.</summary>
    public ContentId<NpcDefinition>? Npc { get; private set; }

    /// <summary>The stack a ground item holds.</summary>
    public GroundItem? GroundItem { get; private set; }

    /// <summary>The owner's quest slots; all empty until the first quest.</summary>
    public ImmutableArray<QuestEntry> QuestLog { get; private set; } = NoQuests;

    /// <summary>The owner's hotbar, or <see langword="null"/> when none is replicated.</summary>
    public ImmutableArray<HotbarSlot>? Hotbar { get; private set; }

    /// <summary>The animation the player started by name.</summary>
    public EmoteView Emote { get; private set; }

    /// <summary>The title and name colour events gave.</summary>
    public NameStyleView NameStyle { get; private set; } = new(string.Empty, 0);

    /// <summary>The values of the text codes last shown.</summary>
    public ImmutableArray<string> TextValues { get; private set; } = [];

    /// <summary>What the player sees of map events.</summary>
    public EventViewsView Events { get; private set; } = EventViewsView.Empty;

    /// <summary>A component the server declares as seen, or its default when none has arrived.</summary>
    /// <remarks>One the owner alone sees never arrives for another player's character.</remarks>
    public T Get<T>()
        where T : unmanaged => TryGet<T>(out var component) ? component : default;

    /// <summary>A component the server declares as seen.</summary>
    /// <returns>False when the server has not sent it.</returns>
    public bool TryGet<T>(out T component)
        where T : unmanaged
    {
        if (_components.GetValueOrDefault(typeof(T)) is T found)
        {
            component = found;
            return true;
        }

        component = default;
        return false;
    }

    /// <summary>The latest authoritative avatar description.</summary>
    public AppearanceView Appearance { get; private set; }

    /// <summary>The latest replicated inventory, or <see langword="null"/> when none is replicated.</summary>
    public InventoryView? Inventory { get; private set; }

    /// <summary>The latest replicated in-flight movement, or <see langword="null"/> when none is replicated.</summary>
    public MovementView? Movement { get; private set; }

    /// <summary>Experience and attributes; only replicated for the owner.</summary>
    public ProgressionView? Progression { get; private set; }

    /// <summary>Worn items by equipment slot; only replicated for the owner.</summary>
    public InventoryView? Equipment { get; private set; }

    /// <summary>The authoritative position samples used for interpolation.</summary>
    public SnapshotHistory<PositionView> PositionHistory { get; }

    /// <summary>The distance this entity has travelled across its retained position history.</summary>
    /// <remarks>
    /// Animation phase advances by the path actually walked, including diagonals and reversals, rather
    /// than by a signed coordinate sum that freezes or runs backwards. A keyframe resets the total
    /// because it replaces the authoritative timeline, and replacing the newest sample swaps that
    /// segment's distance so the total always matches the retained path.
    /// </remarks>
    internal long TravelledUnits { get; private set; }

    /// <summary>Gets the travel distance represented by the authoritative samples and a shown position.</summary>
    /// <param name="shown">The world position the entity is being drawn at this frame.</param>
    /// <returns>
    /// The non-negative distance in world units travelled through the shown position. The newest sample
    /// matching the shown position is used when a retraced path matches several retained segments.
    /// </returns>
    internal long TravelDistanceAt(WorldPosition shown)
    {
        if (!PositionHistory.HasSamples)
        {
            return Math.Max(0, Distance(Position.World, shown));
        }

        int count = PositionHistory.Count;
        if (count < 2)
        {
            return Math.Max(0, Distance(PositionHistory.Newest.Value.World, shown));
        }

        long cumulativeAtNext = TravelledUnits;
        for (var index = count - 2; index >= 0; index--)
        {
            WorldPosition from = PositionHistory.Samples[index].Value.World;
            WorldPosition to = PositionHistory.Samples[index + 1].Value.World;
            long segment = Distance(from, to);
            long cumulativeAtFrom = Math.Max(0, cumulativeAtNext - segment);
            if (IsOnSegment(from, to, shown))
            {
                return Math.Max(0, cumulativeAtFrom + Distance(from, shown));
            }

            cumulativeAtNext = cumulativeAtFrom;
        }

        WorldPosition previous = PositionHistory.Samples[count - 2].Value.World;
        WorldPosition newest = PositionHistory.Samples[count - 1].Value.World;
        long lastSegment = Distance(previous, newest);
        long newestCumulative = Math.Max(0, TravelledUnits);
        if (IsBeyond(previous, newest, shown))
        {
            return Math.Max(0, newestCumulative + Distance(newest, shown));
        }

        long previousCumulative = Math.Max(0, newestCumulative - lastSegment);
        return Math.Max(0, previousCumulative + Distance(previous, shown));
    }

    /// <summary>Re-identifies the entity under a new wire alias.</summary>
    /// <param name="wireId">The new session-scoped alias.</param>
    /// <exception cref="ArgumentException"><paramref name="wireId"/> is <see cref="WireEntityId.None"/>.</exception>
    internal void ApplyAlias(WireEntityId wireId)
    {
        if (wireId.IsNone)
        {
            throw new ArgumentException("An entity alias cannot be the none value.", nameof(wireId));
        }

        WireId = wireId;
    }

    /// <summary>Applies the component set a spawn carried.</summary>
    /// <param name="components">The spawned components.</param>
    /// <param name="serverTick">The tick of the spawning snapshot.</param>
    /// <param name="sequence">The sequence of the spawning snapshot.</param>
    /// <param name="resetHistory">
    /// Whether to drop the existing samples first. A keyframe is authoritative and must not interpolate
    /// across the discontinuity it repairs.
    /// </param>
    internal void ApplySpawn(
        in ReplicaComponentSet components,
        ulong serverTick,
        uint sequence,
        bool resetHistory = false)
    {
        if (resetHistory)
        {
            PositionHistory.Clear();
            TravelledUnits = 0;
        }

        Apply(components, serverTick, sequence);
    }

    /// <summary>Applies the components an update carried.</summary>
    /// <param name="components">The changed components.</param>
    /// <param name="serverTick">The tick of the updating snapshot.</param>
    /// <param name="sequence">The sequence of the updating snapshot.</param>
    internal void ApplyUpdate(in ReplicaComponentSet components, ulong serverTick, uint sequence)
    {
        Apply(components, serverTick, sequence);
    }

    /// <inheritdoc />
    public override string ToString() => $"{Kind}:{WireId}";

    private static long Distance(WorldPosition from, WorldPosition to)
    {
        long deltaX = Math.Abs((long)to.X - from.X);
        long deltaY = Math.Abs((long)to.Y - from.Y);
        if (deltaX > int.MaxValue / 2L || deltaY > int.MaxValue / 2L)
        {
            // Extreme hostile coordinates cannot be squared into a long; keep a monotonic bound.
            return Math.Max(deltaX, deltaY);
        }

        return IntegerMath.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
    }

    private static bool IsOnSegment(WorldPosition from, WorldPosition to, WorldPosition point)
    {
        long deltaX = (long)to.X - from.X;
        long deltaY = (long)to.Y - from.Y;
        Int128 lengthSquared = ((Int128)deltaX * deltaX) + ((Int128)deltaY * deltaY);
        if (lengthSquared <= 0)
        {
            return false;
        }

        long offsetX = (long)point.X - from.X;
        long offsetY = (long)point.Y - from.Y;
        Int128 along = ((Int128)offsetX * deltaX) + ((Int128)offsetY * deltaY);
        return along >= 0 && along <= lengthSquared;
    }

    private static bool IsBeyond(WorldPosition from, WorldPosition to, WorldPosition point)
    {
        long deltaX = (long)to.X - from.X;
        long deltaY = (long)to.Y - from.Y;
        Int128 lengthSquared = ((Int128)deltaX * deltaX) + ((Int128)deltaY * deltaY);
        if (lengthSquared <= 0)
        {
            return false;
        }

        long offsetX = (long)point.X - from.X;
        long offsetY = (long)point.Y - from.Y;
        Int128 along = ((Int128)offsetX * deltaX) + ((Int128)offsetY * deltaY);
        return along > lengthSquared;
    }

    private void Apply(in ReplicaComponentSet components, ulong serverTick, uint sequence)
    {
        if (components.Position is { } position)
        {
            WorldPosition next = position.World;
            if (PositionHistory.HasSamples)
            {
                WorldPosition newest = PositionHistory.Newest.Value.World;
                if (serverTick > PositionHistory.NewestTick)
                {
                    TravelledUnits += Distance(newest, next);
                }
                else if (PositionHistory.Count >= 2)
                {
                    // A duplicate or regressing tick replaces the newest sample, so swap that segment's
                    // contribution instead of keeping the old path length beside a new endpoint.
                    WorldPosition older = PositionHistory.Samples[^2].Value.World;
                    long replaced = Distance(older, newest);
                    long replacement = Distance(older, next);
                    TravelledUnits = Math.Max(0, TravelledUnits - replaced + replacement);
                }
            }

            Position = position;
            PositionHistory.Add(serverTick, sequence, position);
        }

        if (components.Appearance is { } appearance)
        {
            Appearance = appearance;
        }

        if (components.Inventory is { } inventory)
        {
            Inventory = inventory;
        }
        else if (components.InventoryDelta is { } inventoryDelta && Inventory is { } currentInventory)
        {
            Inventory = inventoryDelta.Apply(currentInventory);
        }

        if (components.Movement is { } movement)
        {
            Movement = movement;
        }

        Progression = components.Progression ?? Progression;
        Equipment = components.Equipment ?? Equipment;
        if (!components.Components.IsDefaultOrEmpty)
        {
            foreach (var component in components.Components)
            {
                _components[component.GetType()] = component;
                Present(component);
            }
        }
    }

    // What the screens read: the component itself, or a view where the struct needs converting.
    private void Present(object component)
    {
        switch (component)
        {
            case VitalPools vitals:
                Vitals = vitals;
                break;
            case CustomVitals custom:
                CustomVitals = custom;
                break;
            case ActiveStatuses statuses:
                var active = ImmutableArray.CreateBuilder<StatusInstance>(statuses.ActiveCount);
                foreach (var status in statuses.Slots)
                {
                    if (!status.IsEmpty)
                    {
                        active.Add(status);
                    }
                }

                ActiveStatuses = active.ToImmutable();
                break;
            case PlayerProfile profile:
                Profile = new ProfileView(profile.Name.ToString(), profile.Class);
                break;
            case NpcState npc:
                Npc = npc.Definition;
                break;
            case GroundItem ground:
                GroundItem = ground;
                break;
            case QuestLog quests:
                var entries = ImmutableArray.CreateBuilder<QuestEntry>(CryBits.Gameplay.Shared.Quests.QuestLog.Capacity);
                for (var slot = 0; slot < CryBits.Gameplay.Shared.Quests.QuestLog.Capacity; slot++)
                {
                    entries.Add(quests[slot]);
                }

                QuestLog = entries.MoveToImmutable();
                break;
            case HotbarState hotbar:
                Hotbar = [.. hotbar.Slots];
                break;
            case Emote emote:
                Emote = new EmoteView(emote.Name.ToString(), emote.StartTick);
                break;
            case NameStyle style:
                NameStyle = new NameStyleView(style.Title.ToString(), style.Color);
                break;
            case TextValues texts:
                var values = ImmutableArray.CreateBuilder<string>(texts.Count);
                for (var index = 0; index < texts.Count; index++)
                {
                    values.Add(texts[index].ToString());
                }

                TextValues = values.MoveToImmutable();
                break;
            case EventViews events:
                var seen = ImmutableArray.CreateBuilder<EventSeen>(events.Count);
                for (var index = 0; index < events.Count; index++)
                {
                    seen.Add(new EventSeen(events[index].Placement, events[index].Page));
                }

                var prompt = events.Prompt;
                Events = new EventViewsView(events.Map, seen.MoveToImmutable(), prompt.Event, prompt.Page, prompt.Step, prompt.Choices);
                break;
        }
    }
}
