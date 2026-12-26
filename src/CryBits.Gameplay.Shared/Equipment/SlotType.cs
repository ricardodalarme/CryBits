namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>
/// The kind of slot a hotbar entry refers to.
/// </summary>
/// <remarks>
/// The zero value is <see cref="Inventory"/>, the slot kind a default hotbar entry resolves against.
/// </remarks>
public enum SlotType
{
    /// <summary>The entry refers to an inventory slot.</summary>
    Inventory = 0,

    /// <summary>The entry refers to an equipment slot.</summary>
    Equipment = 1,

    /// <summary>The entry is bound to the hotbar itself.</summary>
    Hotbar = 2,

    /// <summary>A known spell; the binding carries the spell identity.</summary>
    Spell = 3,
}
