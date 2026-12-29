using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Content.Definitions.Events;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>One event copy a player sees, and which of its pages.</summary>
/// <param name="Placement">The index of the copy in its map's event list.</param>
/// <param name="Page">The index of the active page.</param>
public readonly record struct EventView(int Placement, int Page);

/// <summary>The line or question an event is showing a player.</summary>
/// <param name="Event">The event.</param>
/// <param name="Page">The page that is running.</param>
/// <param name="Step">The step of the page with the text.</param>
/// <param name="Choices">One bit for each choice the player is offered.</param>
public readonly record struct EventPrompt(ContentId<EventDefinition> Event, int Page, int Step, int Choices)
{
    /// <summary>Whether something is shown.</summary>
    public bool IsOpen => !Event.IsEmpty;
}

/// <summary>
/// What one player sees of the events on their map. It is all their program is told: a page they cannot see
/// is not named.
/// </summary>
[Component("rpg.event_views", SeenBy = Audience.Owner)]
public readonly struct EventViews : IEquatable<EventViews>
{
    /// <summary>The most events one map can hold.</summary>
    public const int Capacity = 128;

    private readonly Entries _entries;

    private EventViews(MapId map, int count, EventPrompt prompt, in Entries entries)
    {
        Map = map;
        Count = count;
        Prompt = prompt;
        _entries = entries;
    }

    /// <summary>The map the views belong to.</summary>
    public MapId Map { get; }

    /// <summary>How many events are seen.</summary>
    public int Count { get; }

    /// <summary>What an event is asking. While it is open the player stands still.</summary>
    public EventPrompt Prompt { get; }

    /// <summary>Reads one view.</summary>
    public EventView this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count, nameof(index));
            var packed = _entries[index];
            return new EventView((int)(packed >> 8), (int)(packed & 0xFF));
        }
    }

    /// <summary>The views of a map; entries past <see cref="Capacity"/> are dropped.</summary>
    public static EventViews Create(MapId map, EventPrompt prompt, ReadOnlySpan<EventView> views)
    {
        var entries = default(Entries);
        var count = Math.Min(views.Length, Capacity);
        for (var index = 0; index < count; index++)
        {
            entries[index] = ((uint)views[index].Placement << 8) | (byte)views[index].Page;
        }

        return new EventViews(map, count, prompt, entries);
    }

    /// <summary>The same views showing something else.</summary>
    public EventViews WithPrompt(EventPrompt prompt) => new(Map, Count, prompt, _entries);

    /// <summary>Finds the page seen of a copy, or -1.</summary>
    public int PageOf(int placement)
    {
        for (var index = 0; index < Count; index++)
        {
            if ((int)(_entries[index] >> 8) == placement)
            {
                return (int)(_entries[index] & 0xFF);
            }
        }

        return -1;
    }

    /// <inheritdoc />
    public bool Equals(EventViews other)
    {
        if (Map != other.Map || Count != other.Count || Prompt != other.Prompt)
        {
            return false;
        }

        for (var index = 0; index < Count; index++)
        {
            if (_entries[index] != other._entries[index])
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EventViews other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashEventViews(Map, Count, Prompt, MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _entries)[0], Count));

    private static int HashEventViews(MapId map, int count, EventPrompt prompt, ReadOnlySpan<uint> entries)
    {
        const int Head = (2 * StableValueHash.GuidSize) + (4 * StableValueHash.Int32Size);
        Span<byte> buffer = stackalloc byte[Head + (entries.Length * StableValueHash.Int32Size)];
        map.Value.TryWriteBytes(buffer);
        prompt.Event.Value.TryWriteBytes(buffer[StableValueHash.GuidSize..]);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[(2 * StableValueHash.GuidSize)..], count);
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer[((2 * StableValueHash.GuidSize) + StableValueHash.Int32Size)..],
            prompt.Page
        );
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer[((2 * StableValueHash.GuidSize) + (2 * StableValueHash.Int32Size))..],
            prompt.Step
        );
        BinaryPrimitives.WriteInt32LittleEndian(
            buffer[((2 * StableValueHash.GuidSize) + (3 * StableValueHash.Int32Size))..],
            prompt.Choices
        );
        for (var index = 0; index < entries.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(
                buffer[(Head + (index * StableValueHash.Int32Size))..],
                entries[index]
            );
        }

        return StableValueHash.ToHash(buffer);
    }

    /// <summary>Compares two values.</summary>
    public static bool operator ==(EventViews left, EventViews right) => left.Equals(right);

    /// <summary>Compares two values.</summary>
    public static bool operator !=(EventViews left, EventViews right) => !left.Equals(right);

    [InlineArray(Capacity)]
    private struct Entries
    {
        private uint _element;
    }
}
