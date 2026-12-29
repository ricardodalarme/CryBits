using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Statuses;

/// <summary>
/// One diminishing-returns tracking entry for a <see cref="StatusCategory"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct StatusDrEntry : IEquatable<StatusDrEntry>
{
    /// <summary>The empty entry sentinel.</summary>
    public static readonly StatusDrEntry Empty;

    /// <summary>Creates a diminishing-returns tracking entry.</summary>
    /// <param name="category">The status category being tracked.</param>
    /// <param name="applications">Number of applications within the current window (1 = 100%, 2 = 50%, 3 = 25%, 4+ = immune).</param>
    /// <param name="windowEndsAtTick">The simulation tick when diminishing returns reset.</param>
    public StatusDrEntry(StatusCategory category, byte applications, long windowEndsAtTick)
    {
        Category = category;
        Applications = applications;
        WindowEndsAtTick = windowEndsAtTick;
    }

    /// <summary>The status category tracked by this entry.</summary>
    public StatusCategory Category { get; }

    /// <summary>Applications counted during the active window.</summary>
    public byte Applications { get; }

    /// <summary>The tick when this diminishing-returns window expires.</summary>
    public long WindowEndsAtTick { get; }

    /// <summary>Whether this entry is empty.</summary>
    public bool IsEmpty => Applications == 0 || WindowEndsAtTick <= 0;

    /// <inheritdoc />
    public bool Equals(StatusDrEntry other) =>
        Category == other.Category && Applications == other.Applications && WindowEndsAtTick == other.WindowEndsAtTick;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StatusDrEntry other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine((byte)Category, Applications, WindowEndsAtTick);

    /// <summary>Compares two entries for equality.</summary>
    public static bool operator ==(StatusDrEntry left, StatusDrEntry right) => left.Equals(right);

    /// <summary>Compares two entries for inequality.</summary>
    public static bool operator !=(StatusDrEntry left, StatusDrEntry right) => !left.Equals(right);
}

/// <summary>
/// Server-only diminishing-returns and short-immunity tracker for crowd-control statuses.
/// </summary>
[Component("rpg.status_immunity")]
public readonly struct StatusImmunity : IEquatable<StatusImmunity>
{
    /// <summary>Maximum number of status categories tracked concurrently.</summary>
    public const int Capacity = 8;

    private readonly DrEntryBuffer _entries;

    private StatusImmunity(DrEntryBuffer entries)
    {
        _entries = entries;
    }

    /// <summary>Gets an empty immunity tracker.</summary>
    public static StatusImmunity Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> entries.</summary>
    public ReadOnlySpan<StatusDrEntry> Entries => _entries.AsReadOnlySpan();

    /// <summary>Gets the entry at <paramref name="index"/>.</summary>
    public StatusDrEntry GetEntry(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"DR index must be in 0..{Capacity - 1}.");
        }

        return _entries[index];
    }

    /// <summary>Returns a new <see cref="StatusImmunity"/> with one entry replaced.</summary>
    public StatusImmunity WithEntry(int index, StatusDrEntry entry)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"DR index must be in 0..{Capacity - 1}.");
        }

        var copy = _entries;
        copy[index] = entry.IsEmpty ? StatusDrEntry.Empty : entry;
        return new StatusImmunity(copy);
    }

    /// <inheritdoc />
    public bool Equals(StatusImmunity other) => Entries.SequenceEqual(other.Entries);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StatusImmunity other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashStatusDrEntries(Entries);

    private static int HashStatusDrEntries(ReadOnlySpan<StatusDrEntry> entries)
    {
        const int StatusDrEntrySize = 1 + 1 + 8;
        Span<byte> buffer = stackalloc byte[entries.Length * StatusDrEntrySize];
        for (var i = 0; i < entries.Length; i++)
        {
            var dst = buffer[(i * StatusDrEntrySize)..];
            dst[0] = (byte)entries[i].Category;
            dst[1] = entries[i].Applications;
            BinaryPrimitives.WriteInt64LittleEndian(dst[2..], entries[i].WindowEndsAtTick);
        }

        return StableValueHash.ToHash(buffer);
    }

    /// <summary>Compares two trackers for equality.</summary>
    public static bool operator ==(StatusImmunity left, StatusImmunity right) => left.Equals(right);

    /// <summary>Compares two trackers for inequality.</summary>
    public static bool operator !=(StatusImmunity left, StatusImmunity right) => !left.Equals(right);

    [InlineArray(Capacity)]
    private struct DrEntryBuffer
    {
        private StatusDrEntry _element0;

        public readonly ReadOnlySpan<StatusDrEntry> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), Capacity);
    }
}
