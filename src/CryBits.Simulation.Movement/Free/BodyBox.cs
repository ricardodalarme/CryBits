namespace CryBits.Simulation.Movement.Free;

/// <summary>
/// The box at a character's feet that collides with walls, centred on the character's position.
/// </summary>
/// <remarks>
/// The box is half open: it covers <c>[x - HalfWidth, x + HalfWidth)</c>, so a box one tile wide
/// touching two walls exactly fits between them.
/// </remarks>
/// <param name="HalfWidth">Half the width in world units. Must be positive.</param>
/// <param name="HalfHeight">Half the height in world units. Must be positive.</param>
public readonly record struct BodyBox(int HalfWidth, int HalfHeight);
