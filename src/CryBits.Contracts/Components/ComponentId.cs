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
}
