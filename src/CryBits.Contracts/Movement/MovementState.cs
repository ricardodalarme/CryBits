using System.Buffers;
using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Movement;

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
[Component("rpg.movement", SeenBy = Audience.Everyone)]
public readonly record struct MovementState(
    byte Heading,
    MovementMode Mode,
    int SpeedUnitsPerTick,
    bool Moving,
    uint Sequence = 0,
    byte NextHeading = 0,
    MovementMode NextMode = MovementMode.Walk,
    uint NextSequence = 0,
    byte CoastTicks = 0
) : IClientCodec<MovementState>, IPlaceBound<MovementState>
{
    /// <summary>Stands still, at the same pace.</summary>
    public static MovementState AtNewPlace(MovementState value) => new(0, value.Mode, 0, Moving: false);

    // What a client animates from: heading, pace and whether it moved.
    private const int WireSize = 3;

    /// <inheritdoc />
    public static void Write(IBufferWriter<byte> writer, in MovementState value, ulong parts)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var body = writer.GetSpan(WireSize);
        body[0] = value.Heading;
        body[1] = value.Mode == MovementMode.Run ? (byte)1 : (byte)0;
        body[2] = value.Moving ? (byte)1 : (byte)0;
        writer.Advance(WireSize);
    }

    /// <inheritdoc />
    public static bool TryRead(ReadOnlySpan<byte> body, ref MovementState value)
    {
        if (body.Length != WireSize)
        {
            return false;
        }

        value = new MovementState(
            body[0],
            body[1] == (byte)MovementMode.Run ? MovementMode.Run : MovementMode.Walk,
            0,
            body[2] != 0
        );
        return true;
    }
}
