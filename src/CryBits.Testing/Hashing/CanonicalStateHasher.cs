using CryBits.Contracts.Ai;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Vitals;
using CryBits.Simulation.Party;
using CryBits.Simulation.Trade;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;
using MovementComponent = CryBits.Contracts.Movement.MovementState;

namespace CryBits.Testing.Hashing;

/// <summary>
/// Computes the canonical, process-stable state fingerprint of a simulated world.
/// </summary>
/// <remarks>
/// <para>
/// The fingerprint is the incremental <see cref="StateHasher"/> over a byte stream with no padding and no
/// reliance on memory layout or <see cref="object.GetHashCode"/>. Iteration is canonical by construction:
/// live entities are visited in ascending slot order, their components in ascending component identity order,
/// and every component field is written explicitly in a fixed little-endian layout. Dense column order,
/// dictionary order, component registration order, and entity insertion/removal history therefore cannot
/// influence the result; only the logical state can.
/// </para>
/// <para>
/// Every published component of <see cref="ComponentSchemaCatalog"/> has a field-wise writer here, including
/// the inventory, equipment, hotbar, shop, and ground-item components, so a change to any of them changes the
/// hash. A component a module adds is walked field by field in declaration order.
/// </para>
/// <para>
/// Domain aggregates that are not components are appended after the entity stream: party rosters are visited
/// through the per-member query and trade sessions through the registry projection, both ordered by their
/// stable identity. Passing no aggregates hashes component state only.
/// </para>
/// <para>
/// Component revisions and the spatial index are deliberately not part of the stream. A revision describes one
/// process's write history rather than the logical state, and the spatial index is a derived view that the
/// per-tick invariant check verifies against the same positions the stream already covers. Hashing either would
/// make two logically identical worlds disagree because of how they were built, which is exactly what the
/// canonical iteration must not do.
/// </para>
/// <para>
/// This type allocates small scratch arrays per call. It is a verification and diagnostics surface, never a
/// tick-path hot spot.
/// </para>
/// </remarks>
public static class CanonicalStateHasher
{
    /// <summary>Hashes the component state of a world.</summary>
    /// <param name="world">The world to hash.</param>
    /// <returns>The canonical 64-bit fingerprint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    public static ulong Hash(World world) => Hash(world, parties: null, trades: null);

    /// <summary>Hashes the component state and the domain aggregates of a world.</summary>
    /// <param name="world">The world to hash.</param>
    /// <param name="parties">The party query to append, or <see langword="null"/> to skip parties.</param>
    /// <param name="trades">The trade registry to append, or <see langword="null"/> to skip trades.</param>
    /// <returns>The canonical 64-bit fingerprint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    public static ulong Hash(World world, IPartyQuery? parties, TradeRegistry? trades)
    {
        ArgumentNullException.ThrowIfNull(world);

        var hasher = new StateHasher();
        Append(ref hasher, world, parties, trades);
        return hasher.Value;
    }

    /// <summary>Appends the canonical state stream of a world to an incremental hasher.</summary>
    /// <param name="hasher">The running hasher.</param>
    /// <param name="world">The world to append.</param>
    /// <param name="parties">The party query to append, or <see langword="null"/> to skip parties.</param>
    /// <param name="trades">The trade registry to append, or <see langword="null"/> to skip trades.</param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    public static void Append(
        ref StateHasher hasher,
        World world,
        IPartyQuery? parties = null,
        TradeRegistry? trades = null)
    {
        ArgumentNullException.ThrowIfNull(world);

        var columns = SortedColumns(world.Components);

        foreach (var handle in world.Entities.Alive())
        {
            hasher.Append(handle.Index);
            hasher.Append(handle.Generation);
            AppendGuid(ref hasher, world.Entities.Key(handle).Value);

            for (var index = 0; index < columns.Length; index++)
            {
                var column = columns[index];
                if (!column.Has(handle))
                {
                    continue;
                }

                hasher.Append(column.Id);
                AppendComponent(ref hasher, column, handle);
            }
        }

        if (parties is not null)
        {
            AppendParties(ref hasher, world, parties);
        }

        if (trades is not null)
        {
            AppendTrades(ref hasher, trades);
        }
    }

    /// <summary>Appends the sixteen bytes of a GUID in its canonical little-endian layout.</summary>
    /// <param name="hasher">The running hasher.</param>
    /// <param name="value">The identity to append.</param>
    internal static void AppendGuid(ref StateHasher hasher, Guid value)
    {
        Span<byte> buffer = stackalloc byte[16];
        _ = value.TryWriteBytes(buffer);
        hasher.Append(buffer);
    }

    /// <summary>Copies the registered columns into an array ordered by ascending component identity.</summary>
    private static IComponentColumn[] SortedColumns(ComponentRegistry components)
    {
        var columns = new IComponentColumn[components.All.Count];
        var write = 0;

        foreach (var column in components.All)
        {
            columns[write++] = column;
        }

        Array.Sort(columns, static (left, right) => left.Id.CompareTo(right.Id));
        return columns;
    }

    /// <summary>Appends one component value field by field.</summary>
    private static void AppendComponent(ref StateHasher hasher, IComponentColumn column, EntityHandle handle)
    {
        var type = column.ComponentType;

        if (type == typeof(Position))
        {
            AppendPosition(ref hasher, ((ComponentColumn<Position>)column).Read(handle));
            return;
        }

        if (type == typeof(MovementComponent))
        {
            AppendMovement(ref hasher, ((ComponentColumn<MovementComponent>)column).Read(handle));
            return;
        }

        if (type == typeof(VitalPools))
        {
            AppendVitals(ref hasher, ((ComponentColumn<VitalPools>)column).Read(handle));
            return;
        }

        if (type == typeof(Appearance))
        {
            AppendAppearance(ref hasher, ((ComponentColumn<Appearance>)column).Read(handle));
            return;
        }

        if (type == typeof(PlayerProfile))
        {
            AppendPlayerProfile(ref hasher, ((ComponentColumn<PlayerProfile>)column).Read(handle));
            return;
        }

        if (type == typeof(NpcState))
        {
            AppendNpcState(ref hasher, ((ComponentColumn<NpcState>)column).Read(handle));
            return;
        }

        if (type == typeof(PathFollow))
        {
            AppendPathFollow(ref hasher, ((ComponentColumn<PathFollow>)column).Read(handle));
            return;
        }

        if (type == typeof(Aggro))
        {
            AppendAggro(ref hasher, ((ComponentColumn<Aggro>)column).Read(handle));
            return;
        }

        if (type == typeof(AttackState))
        {
            AppendCombat(ref hasher, ((ComponentColumn<AttackState>)column).Read(handle));
            return;
        }

        if (type == typeof(ProgressionState))
        {
            AppendProgression(ref hasher, ((ComponentColumn<ProgressionState>)column).Read(handle));
            return;
        }

        if (type == typeof(Spawn))
        {
            AppendSpawn(ref hasher, ((ComponentColumn<Spawn>)column).Read(handle));
            return;
        }

        if (type == typeof(ZoneTransfer))
        {
            AppendZoneTransfer(ref hasher, ((ComponentColumn<ZoneTransfer>)column).Read(handle));
            return;
        }

        if (type == typeof(InventoryState))
        {
            AppendInventory(ref hasher, ((ComponentColumn<InventoryState>)column).Read(handle));
            return;
        }

        if (type == typeof(EquipmentState))
        {
            AppendEquipment(ref hasher, ((ComponentColumn<EquipmentState>)column).Read(handle));
            return;
        }

        if (type == typeof(HotbarState))
        {
            AppendHotbar(ref hasher, ((ComponentColumn<HotbarState>)column).Read(handle));
            return;
        }

        if (type == typeof(ShopSession))
        {
            AppendShopSession(ref hasher, ((ComponentColumn<ShopSession>)column).Read(handle));
            return;
        }

        if (type == typeof(GroundItem))
        {
            AppendGroundItem(ref hasher, ((ComponentColumn<GroundItem>)column).Read(handle));
            return;
        }

        if (type == typeof(DialogueSession))
        {
            AppendDialogueSession(ref hasher, ((ComponentColumn<DialogueSession>)column).Read(handle));
            return;
        }

        if (type == typeof(QuestLog))
        {
            AppendQuestLog(ref hasher, ((ComponentColumn<QuestLog>)column).Read(handle));
            return;
        }

        // A component a module or a test added. The hasher has no hand-written writer for it.
        AddedComponentHash.Append(ref hasher, column, handle);
    }

    /// <summary>Appends the placement fields.</summary>
    private static void AppendPosition(ref StateHasher hasher, in Position value)
    {
        AppendGuid(ref hasher, value.Map.Value);
        hasher.Append(value.Tile.X);
        hasher.Append(value.Tile.Y);
        hasher.Append(value.World.X);
        hasher.Append(value.World.Y);
        hasher.Append((int)value.Facing);
    }

    /// <summary>Appends the in-flight movement fields.</summary>
    private static void AppendMovement(ref StateHasher hasher, in MovementComponent value)
    {
        hasher.Append((int)value.Heading);
        hasher.Append((int)value.Mode);
        hasher.Append(value.SpeedUnitsPerTick);
        hasher.Append(value.Moving ? (byte)1 : (byte)0);
        hasher.Append(value.Sequence);
        hasher.Append((int)value.NextHeading);
        hasher.Append((int)value.NextMode);
        hasher.Append(value.NextSequence);
        hasher.Append((int)value.CoastTicks);
    }

    /// <summary>Appends the vital pool fields.</summary>
    private static void AppendVitals(ref StateHasher hasher, in VitalPools value)
    {
        hasher.Append(value.Hp);
        hasher.Append(value.Mp);
        hasher.Append(value.MaxHp);
        hasher.Append(value.MaxMp);
    }

    /// <summary>Appends the avatar description fields.</summary>
    private static void AppendAppearance(ref StateHasher hasher, in Appearance value)
    {
        AppendGuid(ref hasher, value.Sprite.Value);
        hasher.Append(value.Palette);
        hasher.Append(value.Gender);
        hasher.Append(value.Hair);
        hasher.Append(value.Body);
    }

    /// <summary>Appends the durable player identity fields.</summary>
    private static void AppendPlayerProfile(ref StateHasher hasher, in PlayerProfile value)
    {
        var fixedName = value.Name;
        var name = fixedName.AsSpan();
        hasher.Append(name.Length);
        hasher.Append(name);
        AppendGuid(ref hasher, value.Class.Value);
        hasher.Append(value.AccessLevel);
    }

    /// <summary>Appends the NPC state fields.</summary>
    private static void AppendNpcState(ref StateHasher hasher, in NpcState value)
    {
        AppendGuid(ref hasher, value.Definition.Value);
        AppendHandle(ref hasher, value.Target);
        hasher.Append(value.SpawnIndex);
        hasher.Append(value.RespawnTick);
    }

    /// <summary>Appends the path fields.</summary>
    private static void AppendPathFollow(ref StateHasher hasher, in PathFollow value)
    {
        hasher.Append(value.Waypoint.X);
        hasher.Append(value.Waypoint.Y);
        hasher.Append(value.Active ? (byte)1 : (byte)0);
    }

    /// <summary>Appends the threat target fields.</summary>
    private static void AppendAggro(ref StateHasher hasher, in Aggro value)
    {
        AppendHandle(ref hasher, value.Target);
        hasher.Append(value.Threat);
        hasher.Append(value.LastUpdatedTick);
    }

    /// <summary>Appends the attack state fields.</summary>
    private static void AppendCombat(ref StateHasher hasher, in AttackState value)
    {
        AppendHandle(ref hasher, value.Target);
        hasher.Append(value.LastAttackTick);
        hasher.Append(value.CooldownTicks);
        hasher.Append(value.LastHitTick);
        hasher.Append(value.FightUntilTick);
        hasher.Append(value.AggressionTick);
        hasher.Append(value.ProtectedUntilTick);
    }

    /// <summary>Appends the progression fields.</summary>
    private static void AppendProgression(ref StateHasher hasher, in ProgressionState value)
    {
        hasher.Append(value.Experience);
        hasher.Append(value.Level);
        hasher.Append(value.StatPoints);
        hasher.Append(value.Strength);
        hasher.Append(value.Endurance);
        hasher.Append(value.Intelligence);
        hasher.Append(value.Agility);
        hasher.Append(value.Will);
        if (!value.CustomStats.IsZero)
        {
            for (var index = 0; index < StatValues.Capacity; index++)
            {
                hasher.Append(value.CustomStats.Get(index));
            }
        }
    }

    /// <summary>Appends the respawn binding fields.</summary>
    private static void AppendSpawn(ref StateHasher hasher, in Spawn value)
    {
        AppendGuid(ref hasher, value.Definition.Value);
        hasher.Append(value.SpawnTile.X);
        hasher.Append(value.SpawnTile.Y);
        hasher.Append(value.RespawnSeconds);
        hasher.Append(value.RespawnAtTick);
        AppendGuid(ref hasher, value.SpawnMap.Value);
    }

    /// <summary>Appends the pending transfer fields.</summary>
    private static void AppendZoneTransfer(ref StateHasher hasher, in ZoneTransfer value)
    {
        AppendGuid(ref hasher, value.TargetZone.Value);
        AppendGuid(ref hasher, value.TargetMap.Value);
        hasher.Append(value.TargetPosition.X);
        hasher.Append(value.TargetPosition.Y);
        hasher.Append((int)value.State);
    }

    /// <summary>Appends every inventory slot in slot order.</summary>
    private static void AppendInventory(ref StateHasher hasher, in InventoryState value) =>
        AppendStacks(ref hasher, value.Slots);

    /// <summary>Appends every equipment slot in slot order.</summary>
    private static void AppendEquipment(ref StateHasher hasher, in EquipmentState value) =>
        AppendStacks(ref hasher, value.Slots);

    /// <summary>Appends every item stack in slot order.</summary>
    private static void AppendStacks(ref StateHasher hasher, ReadOnlySpan<ItemStack> slots)
    {
        hasher.Append(slots.Length);

        for (var index = 0; index < slots.Length; index++)
        {
            AppendGuid(ref hasher, slots[index].Item.Value);
            hasher.Append(slots[index].Amount);
        }
    }

    /// <summary>Appends every hotbar binding in slot order.</summary>
    private static void AppendHotbar(ref StateHasher hasher, in HotbarState value)
    {
        var slots = value.Slots;
        hasher.Append(slots.Length);

        for (var index = 0; index < slots.Length; index++)
        {
            AppendGuid(ref hasher, slots[index].Item.Value);
            hasher.Append((int)slots[index].Type);
        }
    }

    /// <summary>Appends the open shop fields.</summary>
    private static void AppendShopSession(ref StateHasher hasher, in ShopSession value)
    {
        AppendGuid(ref hasher, value.Shop.Value);
        hasher.Append(value.Open ? (byte)1 : (byte)0);
    }

    /// <summary>Appends the ground stack fields.</summary>
    private static void AppendGroundItem(ref StateHasher hasher, in GroundItem value)
    {
        AppendGuid(ref hasher, value.Item.Value);
        hasher.Append(value.Amount);
        hasher.Append(value.DespawnTick);
        AppendGuid(ref hasher, value.Owner.Value);
        hasher.Append(value.OwnedUntilTick);
    }

    /// <summary>Appends the conversation fields.</summary>
    private static void AppendDialogueSession(ref StateHasher hasher, in DialogueSession value)
    {
        AppendHandle(ref hasher, value.Speaker);
        AppendGuid(ref hasher, value.Dialogue.Value);
        hasher.Append(value.Node);
    }

    /// <summary>Appends every quest slot in slot order, including the empty ones.</summary>
    private static void AppendQuestLog(ref StateHasher hasher, in QuestLog value)
    {
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var entry = value[slot];
            AppendGuid(ref hasher, entry.Quest.Value);
            hasher.Append(entry.Kills0);
            hasher.Append(entry.Kills1);
            hasher.Append(entry.Kills2);
            hasher.Append(entry.Kills3);
            hasher.Append(entry.Done ? (byte)1 : (byte)0);
        }
    }

    /// <summary>Appends the slot and generation of a component handle reference.</summary>
    private static void AppendHandle(ref StateHasher hasher, EntityHandle handle)
    {
        hasher.Append(handle.Index);
        hasher.Append(handle.Generation);
    }

    /// <summary>Appends every party roster, ordered by party identity.</summary>
    private static void AppendParties(ref StateHasher hasher, World world, IPartyQuery parties)
    {
        var seen = new List<PartyId>(4);

        foreach (var handle in world.Entities.Alive())
        {
            if (!HasPlayerProfile(world, handle))
            {
                continue;
            }

            var key = world.Entities.Key(handle);
            if (!parties.TryGetParty(key, out var view) || !view.Exists || seen.Contains(view.Id))
            {
                continue;
            }

            seen.Add(view.Id);
            hasher.Append(view.Id.Value);
            AppendGuid(ref hasher, view.Leader.Value);
            hasher.Append(view.MemberCount);

            for (var index = 0; index < view.MemberCount; index++)
            {
                AppendGuid(ref hasher, view.MemberAt(index).Value);
            }
        }
    }

    /// <summary>Appends every trade session, ordered by trade identity.</summary>
    private static void AppendTrades(ref StateHasher hasher, TradeRegistry trades)
    {
        var buffer = new TradeSessionView[TradeRegistry.SessionCapacity];
        var count = trades.CollectSessions(buffer);
        var sessions = new List<TradeSessionView>(count);

        for (var index = 0; index < count; index++)
        {
            sessions.Add(buffer[index]);
        }

        sessions.Sort(static (left, right) => left.Id.CompareTo(right.Id));

        foreach (var session in sessions)
        {
            hasher.Append(session.Id.Value);
            AppendGuid(ref hasher, session.ParticipantA.Value);
            AppendGuid(ref hasher, session.ParticipantB.Value);
            hasher.Append((int)session.State);
            hasher.Append((int)session.Failure);
            hasher.Append((int)session.CancelReason);
            hasher.Append(session.OfferCountA);
            hasher.Append(session.OfferCountB);
            hasher.Append(session.Version);
            hasher.Append(session.ConfirmedA ? (byte)1 : (byte)0);
            hasher.Append(session.ConfirmedB ? (byte)1 : (byte)0);
            hasher.Append(session.CreatedTick);
            hasher.Append(session.InviteExpiryTick);
            AppendOffers(ref hasher, trades.OffersOf(session.Id, session.ParticipantA));
            AppendOffers(ref hasher, trades.OffersOf(session.Id, session.ParticipantB));
        }
    }

    /// <summary>Appends the offer stack of one trade participant.</summary>
    private static void AppendOffers(ref StateHasher hasher, ReadOnlySpan<TradeOffer> offers)
    {
        hasher.Append(offers.Length);

        for (var index = 0; index < offers.Length; index++)
        {
            hasher.Append(offers[index].Slot);
            AppendGuid(ref hasher, offers[index].Item.Value);
            hasher.Append(offers[index].Amount);
        }
    }

    /// <summary>Determines whether an entity carries the player archetype component.</summary>
    private static bool HasPlayerProfile(World world, EntityHandle handle) =>
        world.Components.TryGet<PlayerProfile>(out var profiles) && profiles.Has(handle);
}
