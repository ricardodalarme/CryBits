using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Core.Hashing;
using CryBits.Simulation.Ecs;
using System.Buffers.Binary;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Tests.Systems.Core;

/// <summary>
/// Computes a process-stable hash of the authoritative component state of a world.
/// </summary>
/// <remarks>
/// The hash walks live entities in ascending handle order and writes every component field that the
/// core systems own, in a fixed little-endian layout. It never relies on <see cref="object.GetHashCode"/>
/// or dictionary order, so two runs of the same scenario compare equal across processes.
/// </remarks>
internal static class TestStateHasher
{
    /// <summary>Hashes the authoritative component state of a world.</summary>
    /// <param name="world">The world to hash.</param>
    /// <returns>The process-stable state hash.</returns>
    internal static ContentHash Hash(World world)
    {
        var bytes = new List<byte>(4096);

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

            if (world.Has<MovementState>(handle))
            {
                var movement = world.Read<MovementState>(handle);
                Int32(bytes, movement.Heading);
                Int32(bytes, unchecked((int)movement.Sequence));
                Int32(bytes, (int)movement.Mode);
                Int32(bytes, movement.SpeedUnitsPerTick);
                Byte(bytes, movement.Moving ? (byte)1 : (byte)0);
            }

            if (world.Has<VitalPools>(handle))
            {
                var vitals = world.Read<VitalPools>(handle);
                Int32(bytes, vitals.Hp);
                Int32(bytes, vitals.Mp);
                Int32(bytes, vitals.MaxHp);
                Int32(bytes, vitals.MaxMp);
            }

            if (world.Has<AttackState>(handle))
            {
                var combat = world.Read<AttackState>(handle);
                UInt32(bytes, combat.Target.Index);
                UInt32(bytes, combat.Target.Generation);
                Int64(bytes, combat.LastAttackTick);
                Int32(bytes, combat.CooldownTicks);
                Int64(bytes, combat.LastHitTick);
                Int64(bytes, combat.FightUntilTick);
                Int64(bytes, combat.AggressionTick);
                Int64(bytes, combat.ProtectedUntilTick);
                Int64(bytes, combat.LastSwingTick);
                Int64(bytes, combat.PendingHitTick);
                UInt32(bytes, combat.PendingTarget.Index);
                UInt32(bytes, combat.PendingTarget.Generation);
                Guid(bytes, combat.PendingSource);
            }

            if (world.Has<Aggro>(handle))
            {
                var aggro = world.Read<Aggro>(handle);
                UInt32(bytes, aggro.Target.Index);
                UInt32(bytes, aggro.Target.Generation);
                Int32(bytes, aggro.Threat);
                Int64(bytes, aggro.LastUpdatedTick);
            }

            if (world.Has<ProgressionState>(handle))
            {
                var progression = world.Read<ProgressionState>(handle);
                Int64(bytes, progression.Experience);
                Int32(bytes, progression.Level);
                Int32(bytes, progression.StatPoints);
                Int32(bytes, progression.Strength);
                Int32(bytes, progression.Endurance);
                Int32(bytes, progression.Intelligence);
                Int32(bytes, progression.Agility);
                Int32(bytes, progression.Will);
            }

            if (world.Has<PathFollow>(handle))
            {
                var path = world.Read<PathFollow>(handle);
                Int32(bytes, path.Waypoint.X);
                Int32(bytes, path.Waypoint.Y);
                Byte(bytes, path.Active ? (byte)1 : (byte)0);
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

            if (world.Has<ZoneTransfer>(handle))
            {
                var transfer = world.Read<ZoneTransfer>(handle);
                Guid(bytes, transfer.TargetZone.Value);
                Guid(bytes, transfer.TargetMap.Value);
                Int32(bytes, transfer.TargetPosition.X);
                Int32(bytes, transfer.TargetPosition.Y);
                Int32(bytes, (int)transfer.State);
            }

            if (world.Has<Spawn>(handle))
            {
                var spawn = world.Read<Spawn>(handle);
                Guid(bytes, spawn.Definition.Value);
                Int32(bytes, spawn.SpawnTile.X);
                Int32(bytes, spawn.SpawnTile.Y);
                Int32(bytes, spawn.RespawnSeconds);
                Int64(bytes, spawn.RespawnAtTick);
                Guid(bytes, spawn.SpawnMap.Value);
            }

            if (world.Components.TryGet<InventoryState>(out _) && world.Has<InventoryState>(handle))
            {
                Stacks(bytes, world.Read<InventoryState>(handle).Slots);
            }

            if (world.Components.TryGet<EquipmentState>(out _) && world.Has<EquipmentState>(handle))
            {
                Stacks(bytes, world.Read<EquipmentState>(handle).Slots);
            }

            if (world.Components.TryGet<HotbarState>(out _) && world.Has<HotbarState>(handle))
            {
                var slots = world.Read<HotbarState>(handle).Slots;
                for (var index = 0; index < slots.Length; index++)
                {
                    Guid(bytes, slots[index].Item.Value);
                    Int32(bytes, (int)slots[index].Type);
                }
            }

            if (world.Components.TryGet<ShopSession>(out _) && world.Has<ShopSession>(handle))
            {
                var session = world.Read<ShopSession>(handle);
                Guid(bytes, session.Shop.Value);
                Byte(bytes, session.Open ? (byte)1 : (byte)0);
            }
        }

        return ContentHash.From(bytes.ToArray());
    }

    /// <summary>Appends every slot of an item stack collection in slot order.</summary>
    private static void Stacks(List<byte> bytes, ReadOnlySpan<ItemStack> slots)
    {
        for (var index = 0; index < slots.Length; index++)
        {
            Guid(bytes, slots[index].Item.Value);
            Int32(bytes, slots[index].Amount);
        }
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
