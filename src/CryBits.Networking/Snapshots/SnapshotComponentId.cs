using CryBits.Contracts.Components;

using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// The component numbers the wire layer knows by name, and the update mask. An update names what changed in
/// a 64-bit mask, so a component clients see has a number from 1 to 64.
/// </summary>
public static class SnapshotComponentId
{
    /// <summary>See <see cref="ComponentId.Position"/>.</summary>
    public const ushort Position = ComponentId.Position;

    /// <summary>See <see cref="ComponentId.Movement"/>.</summary>
    public const ushort Movement = ComponentId.Movement;

    /// <summary>See <see cref="ComponentId.Appearance"/>.</summary>
    public const ushort Appearance = ComponentId.Appearance;

    /// <summary>See <see cref="ComponentId.Progression"/>.</summary>
    public const ushort Progression = ComponentId.Progression;

    /// <summary>See <see cref="ComponentId.Inventory"/>.</summary>
    public const ushort Inventory = ComponentId.Inventory;

    /// <summary>See <see cref="ComponentId.Equipment"/>.</summary>
    public const ushort Equipment = ComponentId.Equipment;

    /// <summary>Returns the update-mask bit of a component.</summary>
    /// <param name="id">Component id.</param>
    /// <returns>The bit for ids 1..64, or zero for an id that cannot be masked.</returns>
    public static ulong Mask(ushort id)
    {
        return id is >= 1 and <= 64 ? 1UL << (id - 1) : 0;
    }
}
