namespace CryBits.Contracts.Components;

/// <summary>
/// The numbers of the components that travel in their own layout, because the client gets something other
/// than the stored struct or gets it far smaller. Every other component is numbered when the game is built.
/// </summary>
public static class ComponentId
{
    /// <summary>Placement, sent compact.</summary>
    public const ushort Position = 1;

    /// <summary>Movement, sent compact.</summary>
    public const ushort Movement = 2;

    /// <summary>Appearance; an NPC's and a ground item's is made from content.</summary>
    public const ushort Appearance = 3;

    /// <summary>Progression; the client sees attributes with equipment added.</summary>
    public const ushort Progression = 4;

    /// <summary>The bag, sent as changed slots.</summary>
    public const ushort Inventory = 5;

    /// <summary>Equipment; others see only what changes the look.</summary>
    public const ushort Equipment = 6;
}
