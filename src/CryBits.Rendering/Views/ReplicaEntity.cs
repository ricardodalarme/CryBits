using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Rendering.Views;

/// <summary>
/// One entity in the presentation replica.
/// </summary>
/// <remarks>
/// <para>
/// The entity is view state only: it holds the components the server sent, plus a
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

    // What the screens read where a struct needs converting, built on first read and dropped when the
    // component changes.
    private readonly Dictionary<Type, object> _shown = [];

    internal ReplicaEntity(WireEntityId wireId, EntityKey key, EntityKind kind)
    {
        WireId = wireId;
        Key = key;
        Kind = kind;
        Position = PositionView.Zero;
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

    private static readonly ImmutableArray<QuestEntry> NoQuests =
    [
        .. new QuestEntry[Gameplay.Shared.Quests.QuestLog.Capacity],
    ];

    /// <summary>The health and mana pools.</summary>
    public VitalPools Vitals => Get<VitalPools>();

    /// <summary>The owner's content-defined vital pools.</summary>
    public CustomVitals CustomVitals => Get<CustomVitals>();

    /// <summary>The active status effects.</summary>
    public ImmutableArray<StatusInstance> ActiveStatuses =>
        Shown<ActiveStatuses, ImmutableArray<StatusInstance>>(
            static statuses =>
            {
                var active = ImmutableArray.CreateBuilder<StatusInstance>(statuses.ActiveCount);
                foreach (var status in statuses.Slots)
                {
                    if (!status.IsEmpty)
                    {
                        active.Add(status);
                    }
                }

                return active.ToImmutable();
            },
            out var shown
        )
            ? shown
            : [];

    /// <summary>A player's name, class and staff look.</summary>
    public ProfileView? Profile =>
        Shown<PlayerProfile, ProfileView>(
            static profile =>
                new(profile.Name.ToString(), profile.Class, profile.Mark.ToString(), profile.Color, profile.StaffFlags),
            out var shown
        )
            ? shown
            : null;

    /// <summary>The definition of a non-player character.</summary>
    public ContentId<NpcDefinition>? Npc => TryGet<NpcState>(out var npc) ? npc.Definition : null;

    /// <summary>The stack a ground item holds.</summary>
    public GroundItem? GroundItem => TryGet<GroundItem>(out var ground) ? ground : null;

    /// <summary>The public view of a persistent ground area, or <see langword="null"/> for another entity.</summary>
    public AreaView? Area => TryGet<AreaView>(out var area) ? area : null;

    /// <summary>The friendly ground areas of the local player, or an empty list for any other entity.</summary>
    public AreaFriends FriendlyAreas => TryGet<AreaFriends>(out var friends) ? friends : AreaFriends.Empty;

    /// <summary>The owner's quest slots; all empty until the first quest.</summary>
    public ImmutableArray<QuestEntry> QuestLog =>
        Shown<QuestLog, ImmutableArray<QuestEntry>>(
            static quests =>
            {
                var entries = ImmutableArray.CreateBuilder<QuestEntry>(Gameplay.Shared.Quests.QuestLog.Capacity);
                for (var slot = 0; slot < Gameplay.Shared.Quests.QuestLog.Capacity; slot++)
                {
                    entries.Add(quests[slot]);
                }

                return entries.MoveToImmutable();
            },
            out var shown
        )
            ? shown
            : NoQuests;

    /// <summary>The owner's hotbar, or <see langword="null"/> when none is replicated.</summary>
    public ImmutableArray<HotbarSlot>? Hotbar =>
        Shown<HotbarState, ImmutableArray<HotbarSlot>>(static hotbar => [.. hotbar.Slots], out var shown)
            ? shown
            : null;

    /// <summary>The animation the player started by name.</summary>
    public EmoteView Emote =>
        Shown<Emote, EmoteView>(static emote => new(emote.Name.ToString(), emote.StartTick), out var shown)
            ? shown
            : default;

    /// <summary>The title and name colour events gave.</summary>
    public NameStyleView NameStyle =>
        Shown<NameStyle, NameStyleView>(static style => new(style.Title.ToString(), style.Color), out var shown)
            ? shown
            : new(string.Empty, 0);

    /// <summary>The values of the text codes last shown.</summary>
    public ImmutableArray<string> TextValues =>
        Shown<TextValues, ImmutableArray<string>>(
            static texts =>
            {
                var values = ImmutableArray.CreateBuilder<string>(texts.Count);
                for (var index = 0; index < texts.Count; index++)
                {
                    values.Add(texts[index].ToString());
                }

                return values.MoveToImmutable();
            },
            out var shown
        )
            ? shown
            : [];

    /// <summary>What the player sees of map events.</summary>
    public EventViewsView Events =>
        Shown<EventViews, EventViewsView>(
            static events =>
            {
                var seen = ImmutableArray.CreateBuilder<EventSeen>(events.Count);
                for (var index = 0; index < events.Count; index++)
                {
                    seen.Add(new EventSeen(events[index].Placement, events[index].Page));
                }

                var prompt = events.Prompt;
                return new(events.Map, seen.MoveToImmutable(), prompt.Event, prompt.Page, prompt.Step, prompt.Choices);
            },
            out var shown
        )
            ? shown
            : EventViewsView.Empty;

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
    public AppearanceView Appearance =>
        Shown<Appearance, AppearanceView>(
            static a => new(a.Sprite, a.Palette, a.Gender, a.Hair, a.Body, a.Look),
            out var shown
        )
            ? shown
            : AppearanceView.Blank;

    /// <summary>The latest replicated inventory, or <see langword="null"/> when none is replicated.</summary>
    public InventoryView? Inventory =>
        Shown<InventoryState, InventoryView>(static bag => SlotsOf(bag.Slots), out var shown) ? shown : null;

    /// <summary>The latest replicated in-flight movement, or <see langword="null"/> when none is replicated.</summary>
    public MovementView? Movement =>
        Shown<MovementState, MovementView>(
            static m => new(m.Heading, m.Mode == MovementMode.Run ? MovementPace.Run : MovementPace.Walk, m.Moving),
            out var shown
        )
            ? shown
            : null;

    /// <summary>Experience and attributes; only replicated for the owner.</summary>
    public ProgressionView? Progression =>
        Shown<ProgressionState, ProgressionView>(
            static p =>
            {
                var custom = ImmutableArray.CreateBuilder<int>(StatValues.Capacity);
                for (var index = 0; index < StatValues.Capacity; index++)
                {
                    custom.Add(p.CustomStats.Get(index));
                }

                return new(
                    p.Experience,
                    p.Level,
                    p.StatPoints,
                    p.Strength,
                    p.Endurance,
                    p.Intelligence,
                    p.Agility,
                    p.Will,
                    custom.MoveToImmutable()
                );
            },
            out var shown
        )
            ? shown
            : null;

    /// <summary>Worn items by equipment slot.</summary>
    public InventoryView? Equipment =>
        Shown<EquipmentState, InventoryView>(static worn => SlotsOf(worn.Slots), out var shown) ? shown : null;

    private static InventoryView SlotsOf(ReadOnlySpan<ItemStack> stacks)
    {
        var slots = ImmutableArray.CreateBuilder<InventorySlotView>(stacks.Length);
        foreach (var stack in stacks)
        {
            slots.Add(new InventorySlotView(stack.Item, stack.Amount));
        }

        return new InventoryView(slots.MoveToImmutable());
    }

    private bool Shown<TComponent, TView>(Func<TComponent, TView> show, out TView view)
        where TComponent : unmanaged
    {
        if (_shown.TryGetValue(typeof(TComponent), out var cached))
        {
            view = (TView)cached;
            return true;
        }

        if (!TryGet(out TComponent component))
        {
            view = default!;
            return false;
        }

        view = show(component);
        _shown[typeof(TComponent)] = view!;
        return true;
    }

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

        var count = PositionHistory.Count;
        if (count < 2)
        {
            return Math.Max(0, TravelledUnits + Distance(PositionHistory.Newest.Value.World, shown));
        }

        var cumulativeAtNext = TravelledUnits;
        for (var index = count - 2; index >= 0; index--)
        {
            var from = PositionHistory.Samples[index].Value.World;
            var to = PositionHistory.Samples[index + 1].Value.World;
            var segment = Distance(from, to);
            var cumulativeAtFrom = Math.Max(0, cumulativeAtNext - segment);
            if (IsOnSegment(from, to, shown))
            {
                return Math.Max(0, cumulativeAtFrom + Distance(from, shown));
            }

            cumulativeAtNext = cumulativeAtFrom;
        }

        var previous = PositionHistory.Samples[count - 2].Value.World;
        var newest = PositionHistory.Samples[count - 1].Value.World;
        var lastSegment = Distance(previous, newest);
        var newestCumulative = Math.Max(0, TravelledUnits);
        if (IsBeyond(previous, newest, shown))
        {
            return Math.Max(0, newestCumulative + Distance(newest, shown));
        }

        var previousCumulative = Math.Max(0, newestCumulative - lastSegment);
        return Math.Max(0, previousCumulative + Distance(previous, shown));
    }

    /// <summary>
    /// Makes a character that is in no world, such as an actor of a cutscene: only what it takes to draw it.
    /// </summary>
    /// <param name="key">A name of its own among what is drawn.</param>
    /// <param name="kind">What it looks like.</param>
    /// <param name="components">Its look and placement.</param>
    /// <param name="walked">How far it has walked, in world units.</param>
    /// <returns>The character.</returns>
    public static ReplicaEntity Puppet(
        EntityKey key,
        EntityKind kind,
        in ReplicaComponentSet components,
        long walked = 0
    )
    {
        var entity = new ReplicaEntity(new WireEntityId(1), key, kind);
        entity.ApplySpawn(components, serverTick: 0, sequence: 0);
        entity.TravelledUnits = walked;
        return entity;
    }

    /// <summary>Makes a <see cref="Puppet"/> that looks like a kind of NPC.</summary>
    /// <param name="key">A name of its own among what is drawn.</param>
    /// <param name="npc">The kind.</param>
    /// <param name="map">The map it is on.</param>
    /// <param name="at">Where it stands.</param>
    /// <param name="facing">Which way it faces.</param>
    /// <param name="walking">Whether it is walking.</param>
    /// <param name="walked">How far it has walked, in world units.</param>
    /// <returns>The character.</returns>
    public static ReplicaEntity NpcPuppet(
        EntityKey key,
        NpcDefinition npc,
        MapId map,
        WorldPosition at,
        Direction facing,
        bool walking = false,
        long walked = 0
    )
    {
        ArgumentNullException.ThrowIfNull(npc);
        var look = ReplicaComponentSet.Of(
            new Position(map, at, facing),
            new MovementState(0, MovementMode.Walk, 0, walking),
            new Appearance(npc.Sprite, 0, 0, 0, 0),
            new NpcState(npc.Id, default, -1, 0)
        );
        return Puppet(key, EntityKind.Npc, look, walked);
    }

    // A player that is in no world, holding only what it takes to draw it standing.
    internal static ReplicaEntity Standing(
        ContentId<ClassDefinition> characterClass,
        AssetId sprite,
        ContentId<LookDefinition> look,
        IReadOnlyList<Guid> equipment
    )
    {
        var worn = EquipmentState.Empty;
        for (var index = 0; index < equipment.Count && index < EquipmentState.Capacity; index++)
        {
            if (equipment[index] != Guid.Empty)
            {
                worn = worn.With(index, new ItemStack(new ContentId<ItemDefinition>(equipment[index]), 1));
            }
        }

        var entity = new ReplicaEntity(new WireEntityId(1), new EntityKey(Guid.Empty), EntityKind.Player);
        entity.ApplySpawn(
            ReplicaComponentSet.Of(
                new PlayerProfile(default, characterClass, 0),
                new Appearance(sprite, 0, 0, 0, 0, look),
                worn
            ),
            serverTick: 0,
            sequence: 0
        );
        return entity;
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
        bool resetHistory = false
    )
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
        var deltaX = Math.Abs((long)to.X - from.X);
        var deltaY = Math.Abs((long)to.Y - from.Y);
        if (deltaX > int.MaxValue / 2L || deltaY > int.MaxValue / 2L)
        {
            // Extreme hostile coordinates cannot be squared into a long; keep a monotonic bound.
            return Math.Max(deltaX, deltaY);
        }

        return IntegerMath.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
    }

    private static bool IsOnSegment(WorldPosition from, WorldPosition to, WorldPosition point)
    {
        var deltaX = (long)to.X - from.X;
        var deltaY = (long)to.Y - from.Y;
        var lengthSquared = ((Int128)deltaX * deltaX) + ((Int128)deltaY * deltaY);
        if (lengthSquared <= 0)
        {
            return false;
        }

        var offsetX = (long)point.X - from.X;
        var offsetY = (long)point.Y - from.Y;
        var along = ((Int128)offsetX * deltaX) + ((Int128)offsetY * deltaY);
        return along >= 0 && along <= lengthSquared;
    }

    private static bool IsBeyond(WorldPosition from, WorldPosition to, WorldPosition point)
    {
        var deltaX = (long)to.X - from.X;
        var deltaY = (long)to.Y - from.Y;
        var lengthSquared = ((Int128)deltaX * deltaX) + ((Int128)deltaY * deltaY);
        if (lengthSquared <= 0)
        {
            return false;
        }

        var offsetX = (long)point.X - from.X;
        var offsetY = (long)point.Y - from.Y;
        var along = ((Int128)offsetX * deltaX) + ((Int128)offsetY * deltaY);
        return along > lengthSquared;
    }

    private void Apply(in ReplicaComponentSet components, ulong serverTick, uint sequence)
    {
        if (components.Components.IsDefaultOrEmpty)
        {
            return;
        }

        foreach (var component in components.Components)
        {
            var value = component.Over(_components.GetValueOrDefault(component.Type));
            _components[component.Type] = value;
            _shown.Remove(component.Type);
            if (value is Position position)
            {
                Sample(
                    new PositionView(position.World.ToTile(), position.World, position.Facing, position.Floor),
                    serverTick,
                    sequence
                );
            }
        }
    }

    private void Sample(PositionView position, ulong serverTick, uint sequence)
    {
        var next = position.World;
        if (PositionHistory.HasSamples)
        {
            var newest = PositionHistory.Newest.Value.World;
            if (serverTick > PositionHistory.NewestTick)
            {
                TravelledUnits += Distance(newest, next);
            }
            else if (PositionHistory.Count >= 2)
            {
                // A duplicate or regressing tick replaces the newest sample, so swap that segment's
                // contribution instead of keeping the old path length beside a new endpoint.
                var older = PositionHistory.Samples[^2].Value.World;
                var replaced = Distance(older, newest);
                var replacement = Distance(older, next);
                TravelledUnits = Math.Max(0, TravelledUnits - replaced + replacement);
            }
        }

        Position = position;
        PositionHistory.Add(serverTick, sequence, position);
    }
}
