using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>
/// The authoritative state of one persistent ground area, carried by its own server entity.
/// </summary>
/// <remarks>
/// The component is server-only for now. Sizes are the current runtime sizes so growth can change
/// them without rewriting the content definition. <see cref="PulsesLeft"/> is positive for a finite
/// area and <c>-1</c> for one that lasts until its source dies or leaves the map.
/// </remarks>
/// <param name="Definition">The area definition the entity was created from.</param>
/// <param name="Source">The entity that caused the area, or <see cref="EntityHandle.None"/> for an environment.</param>
/// <param name="Shape">The shape of the area.</param>
/// <param name="RadiusTiles">The current circle radius in tiles.</param>
/// <param name="LengthTiles">The current line or cone length in tiles.</param>
/// <param name="WidthTiles">The current line or rectangle width in tiles.</param>
/// <param name="HeightTiles">The current rectangle height in tiles.</param>
/// <param name="WarningUntilTick">The first tick the area is active and may pulse.</param>
/// <param name="NextPulseTick">The tick the next pulse runs.</param>
/// <param name="PulsesLeft">How many pulses remain, or <c>-1</c> until the source leaves.</param>
/// <param name="CreatedTick">The tick the area was created.</param>
[Component("rpg.area")]
public readonly record struct AreaState(
    ContentId<AreaDefinition> Definition,
    EntityHandle Source,
    AreaShape Shape,
    int RadiusTiles,
    int LengthTiles,
    int WidthTiles,
    int HeightTiles,
    long WarningUntilTick,
    long NextPulseTick,
    int PulsesLeft,
    long CreatedTick
);

/// <summary>
/// The ground areas a character is currently inside, used by the server to tell entering from leaving.
/// </summary>
/// <remarks>
/// The list holds process-local area handles and is never sent to clients or saved. An entity keeps at
/// most <see cref="Capacity"/> overlapping areas; the server clears it when the character changes map.
/// </remarks>
[Component("rpg.area_contact")]
public readonly struct AreaContact : IEquatable<AreaContact>, IPlaceBound<AreaContact>
{
    /// <summary>The most overlapping areas one character is tracked inside.</summary>
    public const int Capacity = 64;

    private readonly AreaHandleBuffer _areas;
#pragma warning disable IDE0032 // _count must keep its field position in the component layout.
    private readonly int _count;
#pragma warning restore IDE0032

    private AreaContact(AreaHandleBuffer areas, int count)
    {
        _areas = areas;
        _count = count;
    }

    /// <summary>No areas.</summary>
    public static AreaContact Empty => default;

    /// <summary>The areas the character is currently inside.</summary>
    public ReadOnlySpan<EntityHandle> Areas => _areas.AsReadOnlySpan()[.._count];

    /// <summary>The number of tracked areas.</summary>
    public int Count => _count;

    /// <summary>Whether no area is tracked.</summary>
    public bool IsEmpty => _count == 0;

    /// <summary>Whether the character is tracked inside an area.</summary>
    /// <param name="area">The area entity handle.</param>
    /// <returns><see langword="true"/> when the area is in the list.</returns>
    public bool Contains(EntityHandle area)
    {
        var areas = Areas;
        for (var index = 0; index < areas.Length; index++)
        {
            if (areas[index] == area)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns a copy with an area added, or the same list when it is already present or full.</summary>
    /// <param name="area">The area entity handle.</param>
    /// <returns>The updated contact list.</returns>
    public AreaContact With(EntityHandle area)
    {
        if (area.IsNone || Contains(area) || _count >= Capacity)
        {
            return this;
        }

        var areas = _areas;
        areas[_count] = area;
        return new AreaContact(areas, _count + 1);
    }

    /// <summary>Returns a copy with an area removed.</summary>
    /// <param name="area">The area entity handle.</param>
    /// <returns>The updated contact list.</returns>
    public AreaContact Without(EntityHandle area)
    {
        var span = Areas;
        for (var index = 0; index < span.Length; index++)
        {
            if (span[index] != area)
            {
                continue;
            }

            var areas = _areas;
            for (var move = index; move < _count - 1; move++)
            {
                areas[move] = areas[move + 1];
            }

            areas[_count - 1] = EntityHandle.None;
            return new AreaContact(areas, _count - 1);
        }

        return this;
    }

    /// <summary>An area contact does not cross a place change.</summary>
    /// <param name="value">The value before the move.</param>
    /// <returns>An empty contact list.</returns>
    public static AreaContact AtNewPlace(AreaContact value) => Empty;

    /// <inheritdoc />
    public bool Equals(AreaContact other)
    {
        if (_count != other._count)
        {
            return false;
        }

        return Areas.SequenceEqual(other.Areas);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AreaContact other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = (ulong)_count;
        var areas = Areas;
        for (var index = 0; index < areas.Length; index++)
        {
            hash = (hash * 1_000_003UL) ^ (((ulong)areas[index].Index << 32) | areas[index].Generation);
        }

        return (int)(hash ^ (hash >> 32));
    }

    [InlineArray(Capacity)]
    private struct AreaHandleBuffer
    {
        private EntityHandle _element0;

        public readonly ReadOnlySpan<EntityHandle> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), Capacity);
    }
}
