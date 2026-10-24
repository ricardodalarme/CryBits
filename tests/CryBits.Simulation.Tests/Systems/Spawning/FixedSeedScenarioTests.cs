using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Systems.Chat;
using CryBits.Simulation.Systems.GroundItems;
using CryBits.Simulation.Systems.Spawning;
using CryBits.Simulation.Tests.Systems.Ai;
using CryBits.Simulation.Tests.Systems.GroundItems;
using System.Buffers.Binary;
using CombatComponent = CryBits.Simulation.Contracts.Components.Combat;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;
using SpawnComponent = CryBits.Simulation.Contracts.Components.Spawn;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Systems.Spawning;

/// <summary>
/// Runs the W4-I domain scenario for sixty fixed-seed ticks and pins its state hash.
/// </summary>
/// <remarks>
/// The scenario exercises the AI path, the death-to-loot transition, the ground-item expiry clock, and the
/// pending zone transfer in one deterministic run. Two independent fixtures built from the same seed and
/// content must produce the same hash; a change to any of those systems changes the hash deliberately.
/// </remarks>
public sealed class FixedSeedScenarioTests
{
    private static readonly ZoneId TargetZone = new(Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee"));

    /// <summary>Two independent runs of the same sixty-tick scenario hash identically.</summary>
    [Fact]
    public void Sixty_tick_scenario_hash_is_stable()
    {
        var first = RunScenario();
        var second = RunScenario();

        Assert.Equal(first, second);
    }

    /// <summary>The pinned hash of the short-clock sixty-tick scenario.</summary>
    [Fact]
    public void Sixty_tick_scenario_hash_is_pinned()
    {
        Assert.Equal(
            ContentHash.Parse("2e2373c4b72c1de431b9680d66d67ad6746d4560f7285176bd89fd48cfa965f8"),
            RunScenario());
    }

    /// <summary>The pinned window really contains the death, its loot, the expiries, and the respawn.</summary>
    [Fact]
    public void Scenario_window_exercises_expiry_and_respawn()
    {
        var zone = BuildScenario(out var npc, out var authoredStack);

        RunTicks(zone, npc, from: 0, to: 10);

        Assert.NotEmpty(zone.Grounds());
        Assert.True(zone.World.Read<VitalsComponent>(npc).IsDead, "the NPC must be dead before it respawns.");
        Assert.True(zone.World.Read<NpcState>(npc).RespawnTick > 0, "the corpse must be pending a respawn.");
        Assert.True(zone.World.Entities.IsAlive(authoredStack), "the authored stack expires later in the window.");

        RunTicks(zone, npc, from: 10, to: 60);

        Assert.False(zone.World.Entities.IsAlive(authoredStack), "the authored stack must expire at its despawn tick.");
        Assert.Empty(zone.Grounds());
        Assert.Equal(0, zone.World.Read<NpcState>(npc).RespawnTick);
        Assert.False(zone.World.Read<VitalsComponent>(npc).IsDead);
        Assert.Equal(10, zone.World.Read<VitalsComponent>(npc).Hp);
    }

    /// <summary>The W4-I plan is accepted with no ambiguous writers or ordering hazards.</summary>
    [Fact]
    public void Domain_graph_is_accepted_without_hazards()
    {
        var zone = new SpawnZone(GroundItemTestKit.NewContent());

        var chat = Assert.Single(zone.Graph.Systems, descriptor => descriptor.SystemType == typeof(ChatSystem));
        var ground = Assert.Single(zone.Graph.Systems, descriptor => descriptor.SystemType == typeof(GroundItemSystem));
        var spawn = Assert.Single(zone.Graph.Systems, descriptor => descriptor.SystemType == typeof(NpcSpawnSystem));
        Assert.Contains(zone.Graph.Systems, descriptor => descriptor.SystemType == typeof(NpcRespawnSystem));

        Assert.Contains(typeof(GroundItem), ground.Reads);
        Assert.Contains(typeof(Position), ground.Reads);
        Assert.Contains(typeof(InventoryState), ground.Writes);
        Assert.Contains(typeof(GroundItem), ground.Writes);
        Assert.Contains(typeof(Position), ground.Writes);

        Assert.Contains(typeof(NpcState), spawn.Reads);
        Assert.Contains(typeof(Position), spawn.Reads);
        Assert.Contains(typeof(SpawnComponent), spawn.Reads);
        Assert.Contains(typeof(Position), spawn.Writes);
        Assert.Contains(typeof(MovementComponent), spawn.Writes);
        Assert.Contains(typeof(VitalsComponent), spawn.Writes);
        Assert.Contains(typeof(NpcState), spawn.Writes);
        Assert.Contains(typeof(Aggro), spawn.Writes);
        Assert.Contains(typeof(CombatComponent), spawn.Writes);
        Assert.Contains(typeof(PathFollow), spawn.Writes);
        Assert.Contains(typeof(SpawnComponent), spawn.Writes);

        Assert.Empty(chat.Writes);
        Assert.Empty(zone.Graph.ReadWriteHazards);
    }

    /// <summary>Builds the pinned scenario without running it.</summary>
    /// <param name="npc">The NPC that dies inside the window.</param>
    /// <param name="authoredStack">The ground stack placed at tick zero with a finite expiry.</param>
    /// <returns>The ready fixture.</returns>
    private static SpawnZone BuildScenario(out EntityHandle npc, out EntityHandle authoredStack)
    {
        var content = GroundItemTestKit.NewContent(
            [new LootEntry(GroundItemTestKit.Rock, 1000, 1, 3)],
            behavior: NpcBehavior.Wander,
            movementSpeed: 64);
        var zone = new SpawnZone(content, groundDespawnTicks: 10);

        var player = AiTestKit.AddPlayer(zone.World, zone.Spatial, 1, new TilePosition(1, 1));
        zone.World.Add(
            player,
            new ZoneTransfer(TargetZone, AiTestKit.Map, new TilePosition(3, 3), TransferState.Requested));

        npc = AiTestKit.AddNpc(
            zone.World,
            zone.Spatial,
            2,
            new TilePosition(4, 4),
            GroundItemTestKit.Looter);

        using (var write = zone.World.Write<SpawnComponent>(npc))
        {
            write.Value = zone.World.Read<SpawnComponent>(npc) with { RespawnSeconds = 1 };
        }

        authoredStack = zone.AddGroundItem(3, new TilePosition(2, 2), GroundItemTestKit.Rock, 2, despawnTick: 20);

        return zone;
    }

    /// <summary>Runs a tick range, killing the NPC at the pinned death tick.</summary>
    private static void RunTicks(SpawnZone zone, EntityHandle npc, int from, int to)
    {
        for (var tick = from; tick < to; tick++)
        {
            if (tick == 5)
            {
                using var write = zone.World.Write<VitalsComponent>(npc);
                write.Value = zone.World.Read<VitalsComponent>(npc) with { Hp = 0 };
            }

            zone.RunTick(tick);
        }
    }

    /// <summary>Runs the scenario once and returns the authoritative state hash.</summary>
    private static ContentHash RunScenario()
    {
        var zone = BuildScenario(out var npc, out _);

        RunTicks(zone, npc, from: 0, to: 60);

        return DomainStateHasher.Hash(zone.World);
    }
}

/// <summary>Computes a process-stable hash of the W4-I authoritative component state.</summary>
internal static class DomainStateHasher
{
    /// <summary>Hashes the components the W4-I systems own, in ascending handle order.</summary>
    internal static ContentHash Hash(World world)
    {
        var bytes = new List<byte>(8192);

        foreach (var handle in world.Entities.Alive())
        {
            UInt32(bytes, handle.Index);
            UInt32(bytes, handle.Generation);

            if (world.Has<Position>(handle))
            {
                var position = world.Read<Position>(handle);
                Guid(bytes, position.Map.Value);
                Int32(bytes, position.Tile.X);
                Int32(bytes, position.Tile.Y);
                Int32(bytes, position.World.X);
                Int32(bytes, position.World.Y);
                Int32(bytes, (int)position.Facing);
            }

            if (world.Has<MovementComponent>(handle))
            {
                var movement = world.Read<MovementComponent>(handle);
                Int32(bytes, movement.Target.X);
                Int32(bytes, movement.Target.Y);
                Int32(bytes, movement.Destination.X);
                Int32(bytes, movement.Destination.Y);
                Int32(bytes, (int)movement.Direction);
                Int32(bytes, (int)movement.Mode);
                Int32(bytes, movement.SpeedUnitsPerTick);
                Byte(bytes, movement.Moving ? (byte)1 : (byte)0);
            }

            if (world.Has<VitalsComponent>(handle))
            {
                var vitals = world.Read<VitalsComponent>(handle);
                Int32(bytes, vitals.Hp);
                Int32(bytes, vitals.Mp);
                Int32(bytes, vitals.MaxHp);
                Int32(bytes, vitals.MaxMp);
            }

            if (world.Has<NpcState>(handle))
            {
                var npc = world.Read<NpcState>(handle);
                Guid(bytes, npc.Definition.Value);
                UInt32(bytes, npc.Target.Index);
                UInt32(bytes, npc.Target.Generation);
                Int32(bytes, npc.SpawnIndex);
                Int64(bytes, npc.RespawnTick);
            }

            if (world.Has<Aggro>(handle))
            {
                var aggro = world.Read<Aggro>(handle);
                UInt32(bytes, aggro.Target.Index);
                UInt32(bytes, aggro.Target.Generation);
                Int32(bytes, aggro.Threat);
                Int64(bytes, aggro.LastUpdatedTick);
            }

            if (world.Has<CombatComponent>(handle))
            {
                var combat = world.Read<CombatComponent>(handle);
                UInt32(bytes, combat.Target.Index);
                UInt32(bytes, combat.Target.Generation);
                Int64(bytes, combat.LastAttackTick);
                Int32(bytes, combat.CooldownTicks);
            }

            if (world.Has<PathFollow>(handle))
            {
                var path = world.Read<PathFollow>(handle);
                UInt64(bytes, path.Steps0);
                UInt64(bytes, path.Steps1);
                Byte(bytes, path.Length);
                Byte(bytes, path.Index);
            }

            if (world.Has<SpawnComponent>(handle))
            {
                var spawn = world.Read<SpawnComponent>(handle);
                Guid(bytes, spawn.Definition.Value);
                Int32(bytes, spawn.SpawnTile.X);
                Int32(bytes, spawn.SpawnTile.Y);
                Int32(bytes, spawn.RespawnSeconds);
                Int64(bytes, spawn.RespawnAtTick);
                Guid(bytes, spawn.SpawnMap.Value);
            }

            if (world.Has<ZoneTransfer>(handle))
            {
                var transfer = world.Read<ZoneTransfer>(handle);
                Guid(bytes, transfer.TargetZone.Value);
                Guid(bytes, transfer.TargetMap.Value);
                Int32(bytes, transfer.TargetPosition.X);
                Int32(bytes, transfer.TargetPosition.Y);
                Int32(bytes, (int)transfer.State);
            }

            if (world.Has<GroundItem>(handle))
            {
                var ground = world.Read<GroundItem>(handle);
                Guid(bytes, ground.Item.Value);
                Int32(bytes, ground.Amount);
                Int64(bytes, ground.DespawnTick);
            }

            if (world.Components.TryGet<InventoryState>(out _) && world.Has<InventoryState>(handle))
            {
                var slots = world.Read<InventoryState>(handle).Slots;
                for (var index = 0; index < slots.Length; index++)
                {
                    Guid(bytes, slots[index].Item.Value);
                    Int32(bytes, slots[index].Amount);
                }
            }
        }

        return ContentHash.From(bytes.ToArray());
    }

    /// <summary>Appends a byte.</summary>
    private static void Byte(List<byte> bytes, byte value) => bytes.Add(value);

    /// <summary>Appends a little-endian 32-bit integer.</summary>
    private static void Int32(List<byte> bytes, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends a little-endian unsigned 32-bit integer.</summary>
    private static void UInt32(List<byte> bytes, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends a little-endian 64-bit integer.</summary>
    private static void Int64(List<byte> bytes, long value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends a little-endian unsigned 64-bit integer.</summary>
    private static void UInt64(List<byte> bytes, ulong value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    /// <summary>Appends the 16 bytes of a GUID.</summary>
    private static void Guid(List<byte> bytes, System.Guid value)
    {
        Span<byte> buffer = stackalloc byte[16];
        value.TryWriteBytes(buffer);
        bytes.AddRange(buffer.ToArray());
    }
}
