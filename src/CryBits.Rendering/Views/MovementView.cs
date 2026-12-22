namespace CryBits.Presentation.Views;

/// <summary>The pace an entity moves at.</summary>
public enum MovementPace : byte
{
    /// <summary>Walking.</summary>
    Walk = 0,

    /// <summary>Running.</summary>
    Run = 1,
}

/// <summary>What the server last said about how an entity is moving.</summary>
/// <param name="Heading">The movement kernel heading: 0 stands, 1 to 64 is an angle.</param>
/// <param name="Pace">Walking or running.</param>
/// <param name="Moving">Whether the entity moved on the server's last tick.</param>
public readonly record struct MovementView(byte Heading, MovementPace Pace, bool Moving)
{
    /// <summary>Gets an entity that is standing.</summary>
    public static readonly MovementView Idle = new(0, MovementPace.Walk, false);
}
