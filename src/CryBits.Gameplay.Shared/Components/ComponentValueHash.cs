using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Core.Ids;
using CryBits.Core.Hashing;
using System.Buffers.Binary;

namespace CryBits.Gameplay.Shared.Components;

/// <summary>
/// The process-stable hashing used by the component value types.
/// </summary>
/// <remarks>
/// <para>
/// Component hashes are persisted and compared across processes, so they must not depend on
/// <see cref="HashCode"/> or on randomized string hashing. Every value is written field by field, in
/// a fixed little-endian layout, and hashed with <see cref="XxHash64"/>.
/// </para>
/// <para>
/// Fields are hashed individually instead of hashing raw struct bytes: padding bytes are
/// indeterminate and would make an otherwise equal value hash differently.
/// </para>
/// </remarks>
internal static class ComponentValueHash
{
    private const int GuidSize = 16;
    private const int Int32Size = 4;
    private const int EntrySize = GuidSize + Int32Size;
    private const int QuestEntrySize = GuidSize + (4 * Int32Size) + 1;

    /// <summary>Hashes one item stack.</summary>
    /// <param name="stack">The stack to hash.</param>
    /// <returns>A process-stable 32-bit hash of the item identity and amount.</returns>
    public static int HashItem(ItemStack stack)
    {
        Span<byte> buffer = stackalloc byte[EntrySize];
        WriteItem(buffer, stack);
        return ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of item stacks.</summary>
    /// <param name="slots">The stacks to hash, in slot order.</param>
    /// <returns>A process-stable 32-bit hash of every slot.</returns>
    public static int HashItems(ReadOnlySpan<ItemStack> slots)
    {
        Span<byte> buffer = stackalloc byte[slots.Length * EntrySize];

        for (var index = 0; index < slots.Length; index++)
        {
            WriteItem(buffer[(index * EntrySize)..], slots[index]);
        }

        return ToHash(buffer);
    }

    /// <summary>Hashes one hotbar binding.</summary>
    /// <param name="slot">The binding to hash.</param>
    /// <returns>A process-stable 32-bit hash of the item identity and slot kind.</returns>
    public static int HashHotbarSlot(HotbarSlot slot)
    {
        Span<byte> buffer = stackalloc byte[EntrySize];
        WriteHotbarSlot(buffer, slot);
        return ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of hotbar bindings.</summary>
    /// <param name="slots">The bindings to hash, in slot order.</param>
    /// <returns>A process-stable 32-bit hash of every binding.</returns>
    public static int HashHotbarSlots(ReadOnlySpan<HotbarSlot> slots)
    {
        Span<byte> buffer = stackalloc byte[slots.Length * EntrySize];

        for (var index = 0; index < slots.Length; index++)
        {
            WriteHotbarSlot(buffer[(index * EntrySize)..], slots[index]);
        }

        return ToHash(buffer);
    }


    /// <summary>Returns a process-stable 32-bit hash of an ordered sequence of integers.</summary>
    /// <param name="values">The integers to hash, in order.</param>
    /// <returns>A process-stable 32-bit hash.</returns>
    public static int HashInts(ReadOnlySpan<int> values)
    {
        Span<byte> buffer = stackalloc byte[values.Length * Int32Size];
        for (var index = 0; index < values.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer[(index * Int32Size)..], values[index]);
        }

        return ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of quest log entries.</summary>
    /// <param name="entries">The entries to hash, in slot order.</param>
    /// <returns>A process-stable 32-bit hash of every slot.</returns>
    public static int HashQuestEntries(ReadOnlySpan<QuestEntry> entries)
    {
        Span<byte> buffer = stackalloc byte[entries.Length * QuestEntrySize];

        for (var index = 0; index < entries.Length; index++)
        {
            WriteQuestEntry(buffer[(index * QuestEntrySize)..], entries[index]);
        }

        return ToHash(buffer);
    }

    /// <summary>Hashes what a player sees of the events on a map.</summary>
    /// <param name="map">The map.</param>
    /// <param name="count">How many events are seen.</param>
    /// <param name="prompt">What is asked.</param>
    /// <param name="entries">The packed views.</param>
    /// <returns>A process-stable 32-bit hash.</returns>
    public static int HashEventViews(Core.Ids.MapId map, int count, EventPrompt prompt, ReadOnlySpan<uint> entries)
    {
        const int Head = (2 * GuidSize) + (4 * Int32Size);
        Span<byte> buffer = stackalloc byte[Head + (entries.Length * Int32Size)];
        map.Value.TryWriteBytes(buffer);
        prompt.Event.Value.TryWriteBytes(buffer[GuidSize..]);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[(2 * GuidSize)..], count);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[((2 * GuidSize) + Int32Size)..], prompt.Page);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[((2 * GuidSize) + (2 * Int32Size))..], prompt.Step);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[((2 * GuidSize) + (3 * Int32Size))..], prompt.Choices);
        for (var index = 0; index < entries.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[(Head + (index * Int32Size))..], entries[index]);
        }

        return ToHash(buffer);
    }

    private static void WriteQuestEntry(Span<byte> destination, QuestEntry entry)
    {
        entry.Quest.Value.TryWriteBytes(destination);
        BinaryPrimitives.WriteInt32LittleEndian(destination[GuidSize..], entry.Kills0);
        BinaryPrimitives.WriteInt32LittleEndian(destination[(GuidSize + Int32Size)..], entry.Kills1);
        BinaryPrimitives.WriteInt32LittleEndian(destination[(GuidSize + (2 * Int32Size))..], entry.Kills2);
        BinaryPrimitives.WriteInt32LittleEndian(destination[(GuidSize + (3 * Int32Size))..], entry.Kills3);
        destination[GuidSize + (4 * Int32Size)] = entry.Done ? (byte)1 : (byte)0;
    }

    private static void WriteItem(Span<byte> destination, ItemStack stack)
    {
        stack.Item.Value.TryWriteBytes(destination);
        BinaryPrimitives.WriteInt32LittleEndian(destination[GuidSize..], stack.Amount);
    }

    private static void WriteHotbarSlot(Span<byte> destination, HotbarSlot slot)
    {
        slot.Item.Value.TryWriteBytes(destination);
        BinaryPrimitives.WriteInt32LittleEndian(destination[GuidSize..], (int)slot.Type);
    }

    private const int StatusInstanceSize = GuidSize + GuidSize + 8 + 8 + 4 + 1;
    private const int StatusDrEntrySize = 1 + 1 + 8;

    /// <summary>Hashes one status instance.</summary>
    public static int HashStatusInstance(StatusInstance instance)
    {
        Span<byte> buffer = stackalloc byte[StatusInstanceSize];
        WriteStatusInstance(buffer, instance);
        return ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of status instances.</summary>
    public static int HashStatusInstances(ReadOnlySpan<StatusInstance> instances)
    {
        Span<byte> buffer = stackalloc byte[instances.Length * StatusInstanceSize];
        for (var i = 0; i < instances.Length; i++)
        {
            WriteStatusInstance(buffer[(i * StatusInstanceSize)..], instances[i]);
        }

        return ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of diminishing-returns entries.</summary>
    public static int HashStatusDrEntries(ReadOnlySpan<StatusDrEntry> entries)
    {
        Span<byte> buffer = stackalloc byte[entries.Length * StatusDrEntrySize];
        for (var i = 0; i < entries.Length; i++)
        {
            var dst = buffer[(i * StatusDrEntrySize)..];
            dst[0] = (byte)entries[i].Category;
            dst[1] = entries[i].Applications;
            BinaryPrimitives.WriteInt64LittleEndian(dst[2..], entries[i].WindowEndsAtTick);
        }

        return ToHash(buffer);
    }

    /// <summary>Hashes a spellbook's slots.</summary>
    public static int HashSpellbook(ReadOnlySpan<SpellSlot> slots)
    {
        Span<byte> buffer = stackalloc byte[slots.Length * (GuidSize + 8)];
        for (var i = 0; i < slots.Length; i++)
        {
            var dst = buffer[(i * (GuidSize + 8))..];
            slots[i].Spell.Value.TryWriteBytes(dst);
            BinaryPrimitives.WriteInt64LittleEndian(dst[GuidSize..], slots[i].ReadyAtTick.Value);
        }

        return ToHash(buffer);
    }

    /// <summary>Hashes a casting state.</summary>
    public static int HashCasting(in Casting value)
    {
        const int Head = GuidSize + 8 + 8 + 8 + 4 + 4;
        const int Entry = GuidSize + 8 + (5 * 4) + 4 + 8;
        Span<byte> buffer = stackalloc byte[Head + (Casting.ProjectileCapacity * Entry)];
        value.Spell.Value.TryWriteBytes(buffer);
        WriteHandle(buffer[GuidSize..], value.Target);
        BinaryPrimitives.WriteInt64LittleEndian(buffer[(GuidSize + 8)..], value.StartTick);
        BinaryPrimitives.WriteInt64LittleEndian(buffer[(GuidSize + 16)..], value.FinishTick);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[(GuidSize + 24)..], value.StartX);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[(GuidSize + 28)..], value.StartY);
        var projectiles = value.Projectiles;
        for (var i = 0; i < projectiles.Length; i++)
        {
            var dst = buffer[(Head + (i * Entry))..];
            var shot = projectiles[i];
            shot.Source.TryWriteBytes(dst);
            WriteHandle(dst[GuidSize..], shot.Target);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(GuidSize + 8)..], shot.X);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(GuidSize + 12)..], shot.Y);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(GuidSize + 16)..], shot.VelocityX);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(GuidSize + 20)..], shot.VelocityY);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(GuidSize + 24)..], shot.Remaining);
            BinaryPrimitives.WriteInt16LittleEndian(dst[(GuidSize + 28)..], shot.Hits);
            BinaryPrimitives.WriteInt16LittleEndian(dst[(GuidSize + 30)..], shot.Floor);
            WriteHandle(dst[(GuidSize + 32)..], shot.LastHit);
        }

        return ToHash(buffer);
    }

    private static void WriteHandle(Span<byte> dst, EntityHandle handle)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dst, handle.Index);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[4..], handle.Generation);
    }

    private static void WriteStatusInstance(Span<byte> dst, StatusInstance instance)
    {
        instance.StatusId.Value.TryWriteBytes(dst);
        instance.Caster.Value.TryWriteBytes(dst[GuidSize..]);
        BinaryPrimitives.WriteInt64LittleEndian(dst[(2 * GuidSize)..], instance.ExpiresAtTick);
        BinaryPrimitives.WriteInt64LittleEndian(dst[(2 * GuidSize + 8)..], instance.NextPulseTick);
        BinaryPrimitives.WriteInt32LittleEndian(dst[(2 * GuidSize + 16)..], instance.ShieldRemaining);
        dst[2 * GuidSize + 20] = instance.Stacks;
    }

    private static int ToHash(ReadOnlySpan<byte> buffer) => unchecked((int)XxHash64.Hash(buffer));
}
