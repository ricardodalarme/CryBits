using CryBits.Contracts.Components;

using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// The component numbers the wire layer knows by name.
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
}
