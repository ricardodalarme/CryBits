using System.Collections.Immutable;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Testing.Invariants;

/// <summary>
/// The per-tick invariant checks of a headless harness run.
/// </summary>
/// <remarks>
/// <para>
/// The checks run after every simulated tick, once the graph has settled and before the next tick begins.
/// They are the harness half of the determinism contract: a state hash proves two runs agree, and these
/// checks prove the agreed state is structurally legal.
/// </para>
/// <para>
/// Every walk is ordered deterministically (ascending entity slots, then ascending party and trade
/// identities) and every message names the invariant and the observed state, so a failure identifies the same
/// entity in every process.
/// </para>
/// <para>
/// Conservation is enforced where it is observable without a second ledger: a slot must hold a canonical stack
/// within its authored cap and kind, a trade reservation must still pin the stack it names, and a trade
/// participant must still be its durable identity. A scenario that needs a whole-world quantity assertion uses
/// <see cref="HarnessWorld.TotalItemQuantity"/>, because loot and a shop deliberately create and destroy items
/// between ticks and a world-level equality check would be wrong for them.
/// </para>
/// </remarks>
public static class HarnessInvariants
{
    /// <summary>Runs every invariant check against the current state of a harness world.</summary>
    /// <param name="harness">The harness world to check.</param>
    /// <returns>The violations observed, in deterministic check order, or an empty array.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="harness"/> is <see langword="null"/>.</exception>
    public static ImmutableArray<InvariantViolation> Check(HarnessWorld harness)
    {
        ArgumentNullException.ThrowIfNull(harness);

        var violations = ImmutableArray.CreateBuilder<InvariantViolation>();
        var tick = harness.Tick;

        CheckHandlesAndKeys(harness, tick, violations);
        CheckDanglingReferences(harness, tick, violations);
        CheckSpatialIndex(harness, tick, violations);
        CheckArchetypes(harness, tick, violations);
        CheckContentReferences(harness, tick, violations);
        CheckInventory(harness, tick, violations);
        CheckTrade(harness, tick, violations);
        CheckParty(harness, tick, violations);
        CheckInjectedFailures(harness, tick, violations);

        return violations.ToImmutable();
    }

    /// <summary>Validates that every live entity has a non-empty, unique key and a real handle.</summary>
    private static void CheckHandlesAndKeys(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var world = harness.World;
        var keys = new HashSet<EntityKey>();

        foreach (var handle in world.Entities.Alive())
        {
            if (handle.IsNone || handle.Generation == 0)
            {
                violations.Add(
                    Violation(
                        InvariantCode.EntityHandle,
                        tick,
                        handle,
                        "the live entity has a malformed handle; a live entity needs a non-zero slot and generation."
                    )
                );
            }

            var key = world.Entities.Key(handle);
            if (key.IsEmpty)
            {
                violations.Add(
                    Violation(
                        InvariantCode.EntityKey,
                        tick,
                        handle,
                        "the live entity has an empty key; every authoritative entity needs a stable identity."
                    )
                );
                continue;
            }

            if (!keys.Add(key))
            {
                violations.Add(
                    Violation(
                        InvariantCode.EntityKey,
                        tick,
                        handle,
                        $"the key {key} is shared by two live entities; a key must identify exactly one entity."
                    )
                );
            }
        }
    }

    /// <summary>Validates that no component references a dead entity.</summary>
    private static void CheckDanglingReferences(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var world = harness.World;

        foreach (var handle in world.Entities.Alive())
        {
            if (Has<AttackState>(world, handle))
            {
                var combat = world.Read<AttackState>(handle);
                if (combat.HasTarget && !world.Entities.IsAlive(combat.Target))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.DanglingReference,
                            tick,
                            handle,
                            $"Combat targets the dead entity {combat.Target}."
                        )
                    );
                }
            }

            if (Has<Aggro>(world, handle))
            {
                var aggro = world.Read<Aggro>(handle);
                if (aggro.HasTarget && !world.Entities.IsAlive(aggro.Target))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.DanglingReference,
                            tick,
                            handle,
                            $"Aggro targets the dead entity {aggro.Target}."
                        )
                    );
                }
            }

            if (Has<NpcState>(world, handle))
            {
                var npc = world.Read<NpcState>(handle);
                if (npc.HasTarget && !world.Entities.IsAlive(npc.Target))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.DanglingReference,
                            tick,
                            handle,
                            $"NpcState targets the dead entity {npc.Target}."
                        )
                    );
                }
            }
        }
    }

    /// <summary>Validates the spatial index against the authoritative positions and occupancy.</summary>
    private static void CheckSpatialIndex(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        try
        {
            harness.Spatial.Validate(harness.World);
        }
        catch (InvalidOperationException exception)
        {
            violations.Add(Violation(InvariantCode.SpatialIndex, tick, EntityHandle.None, exception.Message));
        }
    }

    /// <summary>Validates that every archetype carries the components its systems require.</summary>
    private static void CheckArchetypes(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var world = harness.World;

        foreach (var handle in world.Entities.Alive())
        {
            var isPlayer = Has<PlayerProfile>(world, handle);
            var isNpc = Has<NpcState>(world, handle);
            var isGround = Has<GroundItem>(world, handle);

            if (isPlayer && isNpc)
            {
                violations.Add(
                    Violation(
                        InvariantCode.RequiredComponent,
                        tick,
                        handle,
                        "the entity carries both the player and the NPC archetypes; an entity is exactly one of them."
                    )
                );
            }

            if (isPlayer && isGround)
            {
                violations.Add(
                    Violation(
                        InvariantCode.RequiredComponent,
                        tick,
                        handle,
                        "the entity carries both the player and the ground-item archetypes."
                    )
                );
            }

            if (isNpc && isGround)
            {
                violations.Add(
                    Violation(
                        InvariantCode.RequiredComponent,
                        tick,
                        handle,
                        "the entity carries both the NPC and the ground-item archetypes."
                    )
                );
            }

            if (isPlayer)
            {
                var missing = new List<string>(4);
                AddMissing<Position>(world, handle, missing, "Position");
                AddMissing<MovementState>(world, handle, missing, "Movement");
                AddMissing<VitalPools>(world, handle, missing, "Vitals");
                AddMissing<Appearance>(world, handle, missing, "Appearance");
                AddMissing<ProgressionState>(world, handle, missing, "Progression");
                AddMissing<InventoryState>(world, handle, missing, "InventoryState");
                AddMissing<EquipmentState>(world, handle, missing, "EquipmentState");
                AddMissing<HotbarState>(world, handle, missing, "HotbarState");
                AddMissing<AttackState>(world, handle, missing, "Combat");
                AddMissing<Aggro>(world, handle, missing, "Aggro");
                AddMissing<PathFollow>(world, handle, missing, "PathFollow");
                ReportMissing(violations, tick, handle, "player", missing);
            }
            else if (isNpc)
            {
                var missing = new List<string>(4);
                AddMissing<Position>(world, handle, missing, "Position");
                AddMissing<MovementState>(world, handle, missing, "Movement");
                AddMissing<VitalPools>(world, handle, missing, "Vitals");
                AddMissing<AttackState>(world, handle, missing, "Combat");
                AddMissing<Aggro>(world, handle, missing, "Aggro");
                AddMissing<PathFollow>(world, handle, missing, "PathFollow");
                AddMissing<Spawn>(world, handle, missing, "Spawn");
                ReportMissing(violations, tick, handle, "NPC", missing);
            }
            else if (isGround)
            {
                var missing = new List<string>(2);
                AddMissing<Position>(world, handle, missing, "Position");
                AddMissing<GroundItem>(world, handle, missing, "GroundItem");
                ReportMissing(violations, tick, handle, "ground-item", missing);
            }
        }
    }

    /// <summary>Validates that every component reference resolves in the pinned content snapshot.</summary>
    private static void CheckContentReferences(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var world = harness.World;
        var content = harness.Content;

        foreach (var handle in world.Entities.Alive())
        {
            if (Has<Position>(world, handle))
            {
                var map = world.Read<Position>(handle).Map;
                if (!content.Maps.TryGet(map, out var mapContent))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ContentReference,
                            tick,
                            handle,
                            $"Position names the map {map}, which the pinned content snapshot does not publish."
                        )
                    );
                }
                else if (!mapContent.Definition.Zone.Equals(harness.Zone))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ZoneMembership,
                            tick,
                            handle,
                            $"Position names the map {map} of zone {mapContent.Definition.Zone}, but the harness simulates zone {harness.Zone}."
                        )
                    );
                }
            }

            if (Has<PlayerProfile>(world, handle))
            {
                var profile = world.Read<PlayerProfile>(handle);
                if (!content.Definitions.Classes.TryGet(profile.Class, out _))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ContentReference,
                            tick,
                            handle,
                            $"PlayerProfile names the class {profile.Class}, which the pinned content snapshot does not publish."
                        )
                    );
                }
            }

            if (Has<NpcState>(world, handle))
            {
                var npc = world.Read<NpcState>(handle);
                if (!content.Definitions.Npcs.TryGet(npc.Definition, out _))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ContentReference,
                            tick,
                            handle,
                            $"NpcState names the NPC definition {npc.Definition}, which the pinned content snapshot does not publish."
                        )
                    );
                }
            }

            if (Has<Spawn>(world, handle))
            {
                var spawn = world.Read<Spawn>(handle);
                if (spawn.Definition.IsEmpty)
                {
                    if (Has<NpcState>(world, handle))
                    {
                        violations.Add(
                            Violation(
                                InvariantCode.ContentReference,
                                tick,
                                handle,
                                "the NPC respawn binding carries no definition; only the player death ledger may omit it."
                            )
                        );
                    }
                }
                else if (!content.Definitions.Npcs.TryGet(spawn.Definition, out _))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ContentReference,
                            tick,
                            handle,
                            $"Spawn names the NPC definition {spawn.Definition}, which the pinned content snapshot does not publish."
                        )
                    );
                }

                if (!spawn.SpawnMap.IsEmpty && !content.Maps.TryGet(spawn.SpawnMap, out _))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ContentReference,
                            tick,
                            handle,
                            $"Spawn names the map {spawn.SpawnMap}, which the pinned content snapshot does not publish."
                        )
                    );
                }
            }

            if (Has<GroundItem>(world, handle))
            {
                var ground = world.Read<GroundItem>(handle);
                if (!content.Definitions.Items.TryGet(ground.Item, out _))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ContentReference,
                            tick,
                            handle,
                            $"GroundItem names the item definition {ground.Item}, which the pinned content snapshot does not publish."
                        )
                    );
                }
            }

            if (Has<ShopSession>(world, handle))
            {
                var shop = world.Read<ShopSession>(handle);
                if (shop.IsOpen && !content.Definitions.Shops.TryGet(shop.Shop, out _))
                {
                    violations.Add(
                        Violation(
                            InvariantCode.ContentReference,
                            tick,
                            handle,
                            $"ShopSession names the shop definition {shop.Shop}, which the pinned content snapshot does not publish."
                        )
                    );
                }
            }
        }
    }

    /// <summary>Validates slot canonicality and stack caps across inventory, equipment, and hotbar state.</summary>
    private static void CheckInventory(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var world = harness.World;

        foreach (var handle in world.Entities.Alive())
        {
            if (Has<InventoryState>(world, handle))
            {
                CheckStacks(harness, tick, handle, world.Read<InventoryState>(handle).Slots, "inventory", violations);
            }

            if (Has<EquipmentState>(world, handle))
            {
                CheckEquipment(harness, tick, handle, world.Read<EquipmentState>(handle), violations);
            }

            if (Has<HotbarState>(world, handle))
            {
                var slots = world.Read<HotbarState>(handle).Slots;

                for (var index = 0; index < slots.Length; index++)
                {
                    var slot = slots[index];

                    if (slot.IsEmpty)
                    {
                        continue;
                    }

                    if (!harness.Content.Definitions.Items.TryGet(slot.Item, out _))
                    {
                        violations.Add(
                            Violation(
                                InvariantCode.ContentReference,
                                tick,
                                handle,
                                $"hotbar slot {index} names the item {slot.Item}, which the pinned content snapshot does not publish."
                            )
                        );
                    }

                    if ((uint)slot.Type > (uint)SlotType.Hotbar)
                    {
                        violations.Add(
                            Violation(
                                InvariantCode.InventoryConservation,
                                tick,
                                handle,
                                $"hotbar slot {index} names the undefined slot kind {(int)slot.Type}."
                            )
                        );
                    }
                }
            }
        }
    }

    /// <summary>Validates one collection of item stacks.</summary>
    private static void CheckStacks(
        HarnessWorld harness,
        Tick tick,
        EntityHandle handle,
        ReadOnlySpan<ItemStack> slots,
        string collection,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        for (var index = 0; index < slots.Length; index++)
        {
            var stack = slots[index];

            if (stack.IsEmpty)
            {
                continue;
            }

            if (!harness.Content.Definitions.Items.TryGet(stack.Item, out var definition))
            {
                violations.Add(
                    Violation(
                        InvariantCode.ContentReference,
                        tick,
                        handle,
                        $"{collection} slot {index} names the item {stack.Item}, which the pinned content snapshot does not publish."
                    )
                );
                continue;
            }

            if (stack.Amount <= 0)
            {
                violations.Add(
                    Violation(
                        InvariantCode.InventoryConservation,
                        tick,
                        handle,
                        $"{collection} slot {index} holds a non-positive amount of {stack.Amount}."
                    )
                );
                continue;
            }

            var capacity = definition.Stackable ? Math.Max(definition.MaxStack, 1) : 1;
            if (stack.Amount > capacity)
            {
                violations.Add(
                    Violation(
                        InvariantCode.InventoryConservation,
                        tick,
                        handle,
                        $"{collection} slot {index} holds {stack.Amount} of {stack.Item}, above the authored stack cap of {capacity}."
                    )
                );
            }
        }
    }

    /// <summary>Validates one equipment collection, whose stacks are always single items.</summary>
    private static void CheckEquipment(
        HarnessWorld harness,
        Tick tick,
        EntityHandle handle,
        in EquipmentState equipment,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var slots = equipment.Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            var stack = slots[index];

            if (stack.IsEmpty)
            {
                continue;
            }

            if (!harness.Content.Definitions.Items.TryGet(stack.Item, out var definition))
            {
                violations.Add(
                    Violation(
                        InvariantCode.ContentReference,
                        tick,
                        handle,
                        $"equipment slot {index} names the item {stack.Item}, which the pinned content snapshot does not publish."
                    )
                );
                continue;
            }

            if (definition.EquipSlot is null)
            {
                violations.Add(
                    Violation(
                        InvariantCode.InventoryConservation,
                        tick,
                        handle,
                        $"equipment slot {index} holds {stack.Item}, which is not an equippable definition."
                    )
                );
            }

            if (stack.Amount != 1)
            {
                violations.Add(
                    Violation(
                        InvariantCode.InventoryConservation,
                        tick,
                        handle,
                        $"equipment slot {index} holds {stack.Amount} of {stack.Item}; an equipment slot holds exactly one item."
                    )
                );
            }
        }
    }

    /// <summary>Validates that every trade session is consistent with the world it serves.</summary>
    private static void CheckTrade(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        Span<TradeSessionView> buffer = stackalloc TradeSessionView[TradeRegistry.SessionCapacity];
        var count = harness.Trade.CollectSessions(buffer);

        for (var index = 0; index < count; index++)
        {
            var session = buffer[index];

            if (!session.Exists)
            {
                continue;
            }

            var unfinished =
                session.State
                is TradeState.Inviting
                    or TradeState.Offering
                    or TradeState.Confirmed
                    or TradeState.Committing;

            if (!unfinished)
            {
                continue;
            }

            CheckTradeParticipant(harness, tick, session, session.HandleA, session.ParticipantA, "first", violations);
            CheckTradeParticipant(harness, tick, session, session.HandleB, session.ParticipantB, "second", violations);

            if (!session.HoldsReservations)
            {
                continue;
            }

            CheckTradeOffers(harness, tick, session, session.HandleA, session.ParticipantA, violations);
            CheckTradeOffers(harness, tick, session, session.HandleB, session.ParticipantB, violations);
        }
    }

    /// <summary>Validates that a trade participant handle still resolves to its durable identity.</summary>
    private static void CheckTradeParticipant(
        HarnessWorld harness,
        Tick tick,
        in TradeSessionView session,
        EntityHandle handle,
        EntityKey key,
        string side,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var world = harness.World;

        if (handle.IsNone || !world.Entities.IsAlive(handle))
        {
            violations.Add(
                Violation(
                    InvariantCode.TradeConservation,
                    tick,
                    handle,
                    $"the {side} participant {key} of trade {session.Id} has no live entity; an unfinished session must be cancelled instead."
                )
            );
            return;
        }

        if (!world.Entities.Key(handle).Equals(key))
        {
            violations.Add(
                Violation(
                    InvariantCode.DanglingReference,
                    tick,
                    handle,
                    $"the {side} participant handle of trade {session.Id} resolves to a different durable identity; the session must be cancelled."
                )
            );
        }
    }

    /// <summary>Validates that every reserved offer still pins the stack it names.</summary>
    private static void CheckTradeOffers(
        HarnessWorld harness,
        Tick tick,
        in TradeSessionView session,
        EntityHandle handle,
        EntityKey owner,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var offers = harness.Trade.OffersOf(session.Id, owner);

        if (offers.IsEmpty)
        {
            return;
        }

        if (!harness.World.Entities.IsAlive(handle) || !Has<InventoryState>(harness.World, handle))
        {
            violations.Add(
                Violation(
                    InvariantCode.TradeConservation,
                    tick,
                    handle,
                    $"trade {session.Id} holds {offers.Length} offer(s) for {owner}, which has no readable inventory."
                )
            );
            return;
        }

        var inventory = harness.World.Read<InventoryState>(handle);

        for (var index = 0; index < offers.Length; index++)
        {
            var offer = offers[index];

            if (offer.IsEmpty || (uint)offer.Slot >= InventoryState.Capacity)
            {
                violations.Add(
                    Violation(
                        InvariantCode.TradeConservation,
                        tick,
                        handle,
                        $"trade {session.Id} holds an invalid offer in slot {offer.Slot}."
                    )
                );
                continue;
            }

            if (!harness.Trade.IsSlotReserved(owner, offer.Slot))
            {
                violations.Add(
                    Violation(
                        InvariantCode.TradeConservation,
                        tick,
                        handle,
                        $"trade {session.Id} offers slot {offer.Slot} of {owner} but the registry does not reserve it."
                    )
                );
            }

            var reserved = inventory.GetSlot(offer.Slot);
            if (reserved.IsEmpty || !reserved.Item.Equals(offer.Item) || reserved.Amount < offer.Amount)
            {
                violations.Add(
                    Violation(
                        InvariantCode.TradeConservation,
                        tick,
                        handle,
                        $"the offered slot {offer.Slot} of {owner} no longer holds {offer.Amount} of {offer.Item}; a reservation must pin the stack."
                    )
                );
            }
        }
    }

    /// <summary>Validates party membership consistency for every player in the zone.</summary>
    private static void CheckParty(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var world = harness.World;
        var seen = new List<PartyId>(4);

        foreach (var handle in world.Entities.Alive())
        {
            if (!Has<PlayerProfile>(world, handle))
            {
                continue;
            }

            var key = world.Entities.Key(handle);
            if (!harness.Party.TryGetParty(key, out var view))
            {
                continue;
            }

            if (!view.Exists)
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"the party query returned a view for {key} that names no active party."
                    )
                );
                continue;
            }

            if (!view.Contains(key))
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"the roster of party {view.Id} does not contain its own member {key}."
                    )
                );
            }

            if (seen.Contains(view.Id))
            {
                continue;
            }

            seen.Add(view.Id);

            if (view.MemberCount < 2)
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"party {view.Id} persists with {view.MemberCount} member(s); a party below two members must be dissolved."
                    )
                );
            }

            if (view.MemberCount > PartyRegistry.MaxMembers)
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"party {view.Id} holds {view.MemberCount} members, above the hard limit of {PartyRegistry.MaxMembers}."
                    )
                );
            }

            if (!view.Contains(view.Leader))
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"the leader {view.Leader} of party {view.Id} is not on its roster."
                    )
                );
            }

            CheckPartyRoster(harness, tick, handle, view, violations);
        }
    }

    /// <summary>Validates the roster of one party: unique, non-empty, and cross-referenced members.</summary>
    private static void CheckPartyRoster(
        HarnessWorld harness,
        Tick tick,
        EntityHandle handle,
        in PartyView view,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var members = new List<EntityKey>(view.MemberCount);

        for (var index = 0; index < view.MemberCount; index++)
        {
            var member = view.MemberAt(index);

            if (member.IsEmpty)
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"party {view.Id} holds an empty member identity at roster position {index}."
                    )
                );
                continue;
            }

            if (members.Contains(member))
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"party {view.Id} lists the member {member} more than once."
                    )
                );
                continue;
            }

            members.Add(member);

            if (!harness.TryFindHandle(member, out _))
            {
                // Membership is durable and cross-zone, so a member may be offline in another zone.
                continue;
            }

            if (!harness.Party.TryGetPartyId(member, out var owner))
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"the live member {member} of party {view.Id} does not resolve back to a party."
                    )
                );
            }
            else if (!owner.Equals(view.Id))
            {
                violations.Add(
                    Violation(
                        InvariantCode.PartyConsistency,
                        tick,
                        handle,
                        $"the live member {member} of party {view.Id} resolves to party {owner} instead."
                    )
                );
            }
        }
    }

    /// <summary>Appends the synthetic violations of the configured failure hooks.</summary>
    private static void CheckInjectedFailures(
        HarnessWorld harness,
        Tick tick,
        ImmutableArray<InvariantViolation>.Builder violations
    )
    {
        var hooks = harness.Options.FailureHooks;

        if (hooks.IsDefaultOrEmpty)
        {
            return;
        }

        for (var index = 0; index < hooks.Length; index++)
        {
            if (hooks[index].TryCreateViolation(tick, out var violation))
            {
                violations.Add(violation);
            }
        }
    }

    /// <summary>Adds the name of a missing component to a report list.</summary>
    private static void AddMissing<T>(World world, EntityHandle handle, List<string> missing, string name)
        where T : unmanaged
    {
        if (!Has<T>(world, handle))
        {
            missing.Add(name);
        }
    }

    /// <summary>Reports one archetype's missing components, when any are missing.</summary>
    private static void ReportMissing(
        ImmutableArray<InvariantViolation>.Builder violations,
        Tick tick,
        EntityHandle handle,
        string archetype,
        List<string> missing
    )
    {
        if (missing.Count == 0)
        {
            return;
        }

        violations.Add(
            Violation(
                InvariantCode.RequiredComponent,
                tick,
                handle,
                $"the {archetype} entity is missing required component(s): {string.Join(", ", missing)}."
            )
        );
    }

    /// <summary>Determines whether an entity owns a registered component.</summary>
    private static bool Has<T>(World world, EntityHandle handle)
        where T : unmanaged => world.Components.TryGet<T>(out var column) && column.Has(handle);

    /// <summary>Creates one violation value.</summary>
    private static InvariantViolation Violation(InvariantCode code, Tick tick, EntityHandle handle, string message) =>
        new(code, tick, handle, message);
}
