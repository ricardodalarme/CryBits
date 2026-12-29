using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using CryBits.Content.Definitions.Quests;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Quests;

/// <summary>One accepted quest and how far it is.</summary>
/// <param name="Quest">The quest.</param>
/// <param name="Kills0">Defeats counted for the first objective.</param>
/// <param name="Kills1">Defeats counted for the second objective.</param>
/// <param name="Kills2">Defeats counted for the third objective.</param>
/// <param name="Kills3">Defeats counted for the fourth objective.</param>
/// <param name="Done">Whether it was handed in.</param>
public readonly record struct QuestEntry(
    ContentId<QuestDefinition> Quest,
    int Kills0,
    int Kills1,
    int Kills2,
    int Kills3,
    bool Done
)
{
    /// <summary>Gets the defeats counted for one objective.</summary>
    /// <param name="objective">The objective index, from zero to three.</param>
    /// <returns>The number of defeats counted.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="objective"/> is not a valid objective index (0 through 3).
    /// </exception>
    public int Kills(int objective)
    {
        ValidateObjective(objective);
        return objective switch
        {
            0 => Kills0,
            1 => Kills1,
            2 => Kills2,
            _ => Kills3,
        };
    }

    /// <summary>Returns a copy with the defeats of one objective replaced.</summary>
    /// <param name="objective">The objective index, from zero to three.</param>
    /// <param name="value">The new defeat count.</param>
    /// <returns>The updated entry.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="objective"/> is not a valid objective index (0 through 3).
    /// </exception>
    public QuestEntry WithKills(int objective, int value)
    {
        ValidateObjective(objective);
        return objective switch
        {
            0 => this with { Kills0 = value },
            1 => this with { Kills1 = value },
            2 => this with { Kills2 = value },
            _ => this with { Kills3 = value },
        };
    }

    private static void ValidateObjective(int objective)
    {
        if ((uint)objective >= QuestLog.MaxObjectives)
        {
            throw new ArgumentOutOfRangeException(
                nameof(objective),
                objective,
                $"A quest objective index must be smaller than {QuestLog.MaxObjectives}."
            );
        }
    }
}

/// <summary>The quests a character accepted, active and handed in.</summary>
[Component("rpg.quest_log", Saved = true, Version = 1, SeenBy = Audience.Owner)]
public readonly struct QuestLog : IEquatable<QuestLog>
{
    /// <summary>The most quests a character can have accepted, finished ones included.</summary>
    public const int Capacity = 128;

    /// <summary>The most objectives one quest can track.</summary>
    public const int MaxObjectives = 4;

    [JsonInclude]
    [JsonPropertyName("entries")]
    private readonly QuestEntries _entries;

    private QuestLog(QuestEntries entries)
    {
        _entries = entries;
    }

    /// <summary>Gets the entry at a slot; a slot without a quest has an empty identity.</summary>
    /// <param name="slot">The zero-based quest slot index.</param>
    /// <returns>The quest entry stored in the slot.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="slot"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public QuestEntry this[int slot]
    {
        get
        {
            ValidateSlot(slot);
            return _entries[slot];
        }
    }

    /// <summary>Gets the slot that holds a quest, or -1.</summary>
    /// <param name="quest">The quest identity to find.</param>
    /// <returns>The slot index, or -1 when the quest is not in the log.</returns>
    public int IndexOf(ContentId<QuestDefinition> quest)
    {
        for (var slot = 0; slot < Capacity; slot++)
        {
            if (_entries[slot].Quest == quest)
            {
                return slot;
            }
        }

        return -1;
    }

    /// <summary>Returns a copy with one slot replaced.</summary>
    /// <param name="slot">The zero-based quest slot index.</param>
    /// <param name="entry">The entry to store in the slot.</param>
    /// <returns>A new log; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="slot"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public QuestLog With(int slot, QuestEntry entry)
    {
        ValidateSlot(slot);
        var entries = _entries;
        entries[slot] = entry;
        return new QuestLog(entries);
    }

    /// <inheritdoc />
    public bool Equals(QuestLog other)
    {
        for (var slot = 0; slot < Capacity; slot++)
        {
            if (_entries[slot] != other._entries[slot])
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is QuestLog other && Equals(other);

    /// <inheritdoc />
    /// <remarks>
    /// The hash is a process-stable <c>XxHash64</c> over every slot, so two logs that differ only in a
    /// later slot are not assumed equal by a hash-based collection.
    /// </remarks>
    public override int GetHashCode() => HashQuestEntries(_entries.AsReadOnlySpan());

    private static int HashQuestEntries(ReadOnlySpan<QuestEntry> entries)
    {
        const int QuestEntrySize = StableValueHash.GuidSize + (4 * StableValueHash.Int32Size) + 1;
        Span<byte> buffer = stackalloc byte[entries.Length * QuestEntrySize];
        for (var index = 0; index < entries.Length; index++)
        {
            var destination = buffer[(index * QuestEntrySize)..];
            var entry = entries[index];
            entry.Quest.Value.TryWriteBytes(destination);
            BinaryPrimitives.WriteInt32LittleEndian(destination[StableValueHash.GuidSize..], entry.Kills0);
            BinaryPrimitives.WriteInt32LittleEndian(
                destination[(StableValueHash.GuidSize + StableValueHash.Int32Size)..],
                entry.Kills1
            );
            BinaryPrimitives.WriteInt32LittleEndian(
                destination[(StableValueHash.GuidSize + (2 * StableValueHash.Int32Size))..],
                entry.Kills2
            );
            BinaryPrimitives.WriteInt32LittleEndian(
                destination[(StableValueHash.GuidSize + (3 * StableValueHash.Int32Size))..],
                entry.Kills3
            );
            destination[StableValueHash.GuidSize + (4 * StableValueHash.Int32Size)] = entry.Done ? (byte)1 : (byte)0;
        }

        return StableValueHash.ToHash(buffer);
    }

    /// <summary>Compares two logs.</summary>
    /// <param name="left">The first log.</param>
    /// <param name="right">The second log.</param>
    /// <returns><see langword="true"/> when every slot is equal.</returns>
    public static bool operator ==(QuestLog left, QuestLog right) => left.Equals(right);

    /// <summary>Compares two logs.</summary>
    /// <param name="left">The first log.</param>
    /// <param name="right">The second log.</param>
    /// <returns><see langword="true"/> when at least one slot differs.</returns>
    public static bool operator !=(QuestLog left, QuestLog right) => !left.Equals(right);

    private static void ValidateSlot(int slot)
    {
        if ((uint)slot >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slot),
                slot,
                $"A quest log slot must be smaller than {Capacity}."
            );
        }
    }

    [InlineArray(Capacity)]
    private struct QuestEntries
    {
        private QuestEntry _element;

        /// <summary>Gets a read-only span over every quest slot.</summary>
        /// <returns>A span of <see cref="Capacity"/> entries.</returns>
        public readonly ReadOnlySpan<QuestEntry> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element), Capacity);
    }
}
