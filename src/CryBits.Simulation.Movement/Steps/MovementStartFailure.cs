namespace CryBits.Simulation.Movement.Steps;

/// <summary>
/// The reason a movement step was not started.
/// </summary>
/// <remarks>
/// The zero value is <see cref="None"/> so a successful result carries a meaningful default. The
/// enum is stable and ordered; it is part of the movement kernel contract.
/// </remarks>
public enum MovementStartFailure
{
    /// <summary>The step was accepted.</summary>
    None = 0,

    /// <summary>The requested direction is not one of the four cardinal directions.</summary>
    NotCardinal = 1,

    /// <summary>The actor is already committed to a step in a different direction.</summary>
    AlreadyMoving = 2,

    /// <summary>The destination tile is outside the map bounds.</summary>
    OutOfBounds = 3,

    /// <summary>The destination tile is statically blocked or dynamically occupied.</summary>
    Blocked = 4,

    /// <summary>The movement rules are not initialized or the mode has no positive speed.</summary>
    InvalidRules = 5,
}
