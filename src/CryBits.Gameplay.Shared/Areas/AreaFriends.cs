using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>
/// The ground areas a player sees as friendly (their own or their party's). It lives on the player
/// entity and is replicated only to that player, so reconnect, late join, lost snapshots and keyframes
/// all restore the same friendly styling without carrying any area owner identity to other viewers.
/// </summary>
/// <remarks>
/// The list holds durable area entity keys and is never saved. It keeps at most
/// <see cref="Capacity"/> friendly areas; extra areas draw in the hostile style. Only the used keys
/// travel, so an empty list costs one body byte instead of the whole inline buffer.
/// </remarks>
[Component("rpg.area_friends", SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly struct AreaFriends : IEquatable<AreaFriends>, IPlaceBound<AreaFriends>, IClientCodec<AreaFriends>
{
    /// <summary>The most friendly areas one player tracks for drawing.</summary>
    public const int Capacity = 32;

    private readonly AreaKeyBuffer _areas;
#pragma warning disable IDE0032 // _count must keep its field position in the component layout.
    private readonly int _count;
#pragma warning restore IDE0032
    private readonly int _serial;

    private AreaFriends(AreaKeyBuffer areas, int count, int serial = 0)
    {
        _areas = areas;
        _count = count;
        _serial = serial;
    }

    /// <summary>No friendly areas.</summary>
    public static AreaFriends Empty => default;

    /// <summary>The friendly area keys currently tracked.</summary>
    public ReadOnlySpan<EntityKey> Areas => _areas.AsReadOnlySpan()[.._count];

    /// <summary>The number of tracked friendly areas.</summary>
    public int Count => _count;

    /// <summary>Whether no friendly area is tracked.</summary>
    public bool IsEmpty => _count == 0;

    /// <summary>
    /// Whether the list has ever changed from its default state, even if it is now empty. A changed empty
    /// list still travels to clear the client's friendly styling; a pristine list is left out of spawns.
    /// </summary>
    public bool HasChanged => _serial != 0;

    /// <summary>Whether an area is tracked as friendly.</summary>
    /// <param name="area">The area entity's durable key.</param>
    /// <returns><see langword="true"/> when the area is in the list.</returns>
    public bool Contains(EntityKey area)
    {
        var areas = Areas;
        for (var index = 0; index < areas.Length; index++)
        {
            if (areas[index].Equals(area))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns a copy with an area added, or the same list when it is already present or full.</summary>
    /// <param name="area">The area entity's durable key.</param>
    /// <returns>The updated friendly list.</returns>
    public AreaFriends With(EntityKey area)
    {
        if (area.IsEmpty || Contains(area) || _count >= Capacity)
        {
            return this;
        }

        var areas = _areas;
        areas[_count] = area;
        return new AreaFriends(areas, _count + 1, NextSerial(_serial));
    }

    /// <summary>Returns a copy with an area removed.</summary>
    /// <param name="area">The area entity's durable key.</param>
    /// <returns>The updated friendly list.</returns>
    public AreaFriends Without(EntityKey area)
    {
        var span = Areas;
        for (var index = 0; index < span.Length; index++)
        {
            if (!span[index].Equals(area))
            {
                continue;
            }

            var areas = _areas;
            for (var move = index; move < _count - 1; move++)
            {
                areas[move] = areas[move + 1];
            }

            areas[_count - 1] = EntityKey.Empty;
            return new AreaFriends(areas, _count - 1, NextSerial(_serial));
        }

        return this;
    }

    /// <summary>Returns a changed empty list when any area is tracked.</summary>
    /// <returns>An empty list that still travels to clear the client.</returns>
    public AreaFriends WithoutAll() => _count == 0 ? this : new AreaFriends(default, 0, NextSerial(_serial));

    /// <summary>A friendly-area list does not cross a place change.</summary>
    /// <param name="value">The value before the move.</param>
    /// <returns>An empty list; a non-empty list stays marked so the client clears it.</returns>
    public static AreaFriends AtNewPlace(AreaFriends value) => value.WithoutAll();

    /// <summary>Writes the count and each used area key in order.</summary>
    /// <param name="writer">The destination of the body.</param>
    /// <param name="value">The friendly-area list.</param>
    /// <param name="parts">Ignored; the whole list travels.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    public static void Write(IBufferWriter<byte> writer, in AreaFriends value, ulong parts)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var count = value._count;
        var body = writer.GetSpan(1 + (count * 16));
        body[0] = (byte)count;
        var offset = 1;
        var areas = value.Areas;
        for (var index = 0; index < areas.Length; index++)
        {
            _ = areas[index].Value.TryWriteBytes(body.Slice(offset, 16));
            offset += 16;
        }

        writer.Advance(offset);
    }

    /// <summary>Reads a friendly-area list body.</summary>
    /// <param name="body">The body the server wrote.</param>
    /// <param name="value">The value to replace when the body is valid.</param>
    /// <returns><see langword="false"/> for a malformed body; <paramref name="value"/> is left unchanged.</returns>
    public static bool TryRead(ReadOnlySpan<byte> body, ref AreaFriends value)
    {
        if (body.Length == 0)
        {
            return false;
        }

        int count = body[0];
        if (count > Capacity || body.Length != 1 + (count * 16))
        {
            return false;
        }

        var areas = default(AreaKeyBuffer);
        for (var index = 0; index < count; index++)
        {
            var key = new EntityKey(new Guid(body.Slice(1 + (index * 16), 16)));
            if (key.IsEmpty)
            {
                return false;
            }

            for (var earlier = 0; earlier < index; earlier++)
            {
                if (areas[earlier].Equals(key))
                {
                    return false;
                }
            }

            areas[index] = key;
        }

        value = new AreaFriends(areas, count);
        return true;
    }

    /// <inheritdoc />
    public bool Equals(AreaFriends other)
    {
        if (_count != other._count)
        {
            return false;
        }

        return Areas.SequenceEqual(other.Areas);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AreaFriends other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = (ulong)_count;
        var areas = Areas;
        for (var index = 0; index < areas.Length; index++)
        {
            hash = (hash * 1_000_003UL) ^ (ulong)areas[index].Value.GetHashCode();
        }

        return (int)(hash ^ (hash >> 32));
    }

    private static int NextSerial(int current) => current == int.MaxValue ? 1 : current + 1;

    [InlineArray(Capacity)]
    private struct AreaKeyBuffer
    {
        private EntityKey _element0;

        public readonly ReadOnlySpan<EntityKey> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), Capacity);
    }
}
