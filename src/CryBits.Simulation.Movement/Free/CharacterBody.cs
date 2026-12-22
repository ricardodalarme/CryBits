namespace CryBits.Simulation.Movement.Free;

/// <summary>
/// The feet box and corner nudge of every character, shared by the server and client prediction.
/// </summary>
public static class CharacterBody
{
    /// <summary>The largest corner overlap a character slips past, in world units.</summary>
    public const int CornerNudge = 256;

    /// <summary>The box at a character's feet: 640 by 448 world units.</summary>
    public static BodyBox Box => new(320, 224);
}
