namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The movement input an entity is following.
/// </summary>
/// <remarks>
/// A heading is the byte of the movement kernel's <c>Heading</c>: zero stands, 1 to 64 is an angle.
/// One input is consumed per tick. A second input that arrives in the same tick waits in the
/// <c>Next</c> fields, so network jitter does not lose steps and sending faster moves nobody faster.
/// </remarks>
/// <param name="Heading">The heading being followed.</param>
/// <param name="Mode">The pace.</param>
/// <param name="SpeedUnitsPerTick">World units travelled per tick.</param>
/// <param name="Moving">Whether the entity moved on the last tick.</param>
/// <param name="Sequence">The sequence of the last processed move command, or zero.</param>
/// <param name="NextHeading">The waiting input's heading.</param>
/// <param name="NextMode">The waiting input's pace.</param>
/// <param name="NextSequence">The waiting input's sequence, or zero when none waits.</param>
/// <param name="CoastTicks">Ticks the heading has been repeated because no input arrived.</param>
public readonly record struct Movement(
    byte Heading,
    MovementMode Mode,
    int SpeedUnitsPerTick,
    bool Moving,
    uint Sequence = 0,
    byte NextHeading = 0,
    MovementMode NextMode = MovementMode.Walk,
    uint NextSequence = 0,
    byte CoastTicks = 0);
