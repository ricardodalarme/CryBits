using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Movement.Free;
using System.Collections.Immutable;

namespace CryBits.Client.Runtime.Input;

/// <summary>
/// What a pending client command asks the server to do.
/// </summary>
public enum ClientCommandKind : byte
{
    /// <summary>Step one tile in a cardinal direction.</summary>
    Move = 0,

    /// <summary>Attack the currently selected target.</summary>
    Attack = 1,

    /// <summary>Trigger one hotbar binding.</summary>
    UseHotbar = 2,

    /// <summary>Use one inventory slot.</summary>
    UseItem = 3,
}

/// <summary>
/// One generated command, kept until the server acknowledges it.
/// </summary>
/// <remarks>
/// <para>
/// The pending command is the replayable form of a request: it carries everything the client needs to
/// reproduce the effect locally, which for movement is the direction and the pace. Attack and item
/// commands carry no target because targeting is resolved at the send boundary, so they have no local
/// effect to replay.
/// </para>
/// <para>
/// <see cref="Sequence"/> is unique and monotonic for the session, including across command kinds, so a
/// single acknowledgement can retire every command up to and including it.
/// </para>
/// </remarks>
/// <param name="Sequence">The monotonic client sequence; never zero.</param>
/// <param name="Kind">What the command asks for.</param>
/// <param name="Direction">The cardinal direction of a move command, otherwise <see cref="Direction.None"/>.</param>
/// <param name="Mode">The pace of a move command.</param>
/// <param name="Slot">The hotbar or inventory slot of a use command, otherwise ignored.</param>
/// <param name="Heading">The movement kernel heading of a move.</param>
public readonly record struct PendingCommand(
    uint Sequence,
    ClientCommandKind Kind,
    Direction Direction,
    MovementMode Mode,
    int Slot,
    byte Heading = 0)
{
    /// <summary>Creates a move command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="heading">The movement kernel heading.</param>
    /// <param name="mode">The pace.</param>
    /// <returns>The pending move command.</returns>
    public static PendingCommand Move(uint sequence, Heading heading, MovementMode mode) =>
        new(sequence, ClientCommandKind.Move, heading.Facing, mode, Slot: 0, heading.Value);

    /// <summary>Creates an attack command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="direction">The direction the character faces when attacking.</param>
    /// <returns>The pending attack command.</returns>
    public static PendingCommand Attack(uint sequence, Direction direction) =>
        new(sequence, ClientCommandKind.Attack, direction, MovementMode.Walk, Slot: 0);

    /// <summary>Creates a hotbar command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="slot">The zero-based hotbar binding.</param>
    /// <returns>The pending hotbar command.</returns>
    public static PendingCommand UseHotbar(uint sequence, int slot) =>
        new(sequence, ClientCommandKind.UseHotbar, Direction.None, MovementMode.Walk, slot);

    /// <summary>Creates an inventory-use command.</summary>
    /// <param name="sequence">The monotonic client sequence; never zero.</param>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <returns>The pending inventory-use command.</returns>
    public static PendingCommand UseItem(uint sequence, int slot) =>
        new(sequence, ClientCommandKind.UseItem, Direction.None, MovementMode.Walk, slot);
}

/// <summary>
/// Samples player input at a fixed rate and emits sequenced commands.
/// </summary>
/// <remarks>
/// <para>
/// Sampling is defined in ticks, not in time: the host calls <see cref="Generate"/> once per simulation
/// tick with the tick number, and the generator emits only when the tick is a sample tick. At 60 ticks
/// per second and 30 samples per second that is every second tick. The rate is part of the protocol
/// contract, so a slower host samples less and a faster one does not spam the server.
/// </para>
/// <para>
/// The sequence is monotonic for the life of the session and is shared by every command kind, so one
/// acknowledgement retires everything up to it. Zero is reserved by the command contract; a wrap past
/// <see cref="uint.MaxValue"/> is an error rather than a silent restart, because a wrapped sequence
/// would make the server treat new commands as already processed. A reconnect calls
/// <see cref="Reset"/>.
/// </para>
/// <para>
/// The generator holds no clock and no mutable input state: it reads one frame and returns immutable
/// commands.
/// </para>
/// </remarks>
public sealed class CommandGenerator
{
    private readonly EntityHandle _actor;
    private readonly long _sampleIntervalTicks;
    private uint _sequence;
    private Direction _facing = Direction.Down;

    /// <summary>Creates a generator.</summary>
    /// <param name="actor">The entity the commands act for; must not be <see cref="EntityHandle.None"/>.</param>
    /// <param name="ticksPerSecond">The tick rate the host runs at; must be positive.</param>
    /// <param name="samplesPerSecond">The input sample rate; must be positive and divide the tick rate.</param>
    /// <param name="startSequence">
    /// The last sequence already used, or zero for a fresh session. Resuming a recorded session passes
    /// its last sequence so the stream continues instead of restarting.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A rate is not positive, the sample rate does not divide the tick rate, or
    /// <paramref name="actor"/> is <see cref="EntityHandle.None"/>.
    /// </exception>
    public CommandGenerator(
        EntityHandle actor,
        int ticksPerSecond = 60,
        int samplesPerSecond = 30,
        uint startSequence = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticksPerSecond);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samplesPerSecond);

        if (ticksPerSecond % samplesPerSecond != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(samplesPerSecond),
                samplesPerSecond,
                "The sample rate must divide the tick rate.");
        }

        if (actor.IsNone)
        {
            throw new ArgumentOutOfRangeException(nameof(actor), actor, "A command needs a real actor.");
        }

        _actor = actor;
        _sampleIntervalTicks = ticksPerSecond / samplesPerSecond;
        _sequence = startSequence;
    }

    /// <summary>The entity the generated commands act for.</summary>
    public EntityHandle Actor => _actor;

    /// <summary>How many ticks pass between input samples.</summary>
    public int SampleIntervalTicks => (int)_sampleIntervalTicks;

    /// <summary>The last generated sequence; zero before the first command.</summary>
    public uint Sequence => _sequence;

    /// <summary>The direction of the most recent movement command.</summary>
    public Direction Facing => _facing;

    /// <summary>Returns whether a tick is an input sample tick.</summary>
    /// <param name="tick">The simulation tick; must not be negative.</param>
    /// <returns><see langword="true"/> when the generator samples on this tick.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tick"/> is negative.</exception>
    public bool ShouldSample(long tick)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tick);

        return tick % _sampleIntervalTicks == 0;
    }

    /// <summary>Generates the commands for one tick.</summary>
    /// <param name="tick">The simulation tick; must not be negative.</param>
    /// <param name="frame">The input frame for the tick.</param>
    /// <returns>
    /// The commands to send, in sequence order, or an empty array when the tick is not a sample tick or
    /// the frame carries no input.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tick"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">The command sequence wrapped.</exception>
    /// <remarks>
    /// A sample tick emits at most one command per input kind, each with its own sequence. The movement
    /// command is emitted first so a frame that both moves and acts is ordered that way for the server.
    /// </remarks>
    public ImmutableArray<PendingCommand> Generate(long tick, in InputFrame frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tick);

        if (!ShouldSample(tick) || frame.IsEmpty)
        {
            return [];
        }

        var commands = ImmutableArray.CreateBuilder<PendingCommand>(4);

        if (frame.MoveDirection is { } direction)
        {
            _facing = direction;
            var delta = direction.Delta();
            commands.Add(PendingCommand.Move(NextSequence(), Heading.FromVector(delta.X, delta.Y), frame.MoveMode));
        }

        if (frame.AttackPressed)
        {
            commands.Add(PendingCommand.Attack(NextSequence(), _facing));
        }

        if (frame.UseHotbarSlot is { } hotbarSlot)
        {
            commands.Add(PendingCommand.UseHotbar(NextSequence(), hotbarSlot));
        }

        if (frame.UseItemSlot is { } itemSlot)
        {
            commands.Add(PendingCommand.UseItem(NextSequence(), itemSlot));
        }

        return commands.ToImmutable();
    }

    /// <summary>Restarts the sequence for a new session.</summary>
    /// <remarks>
    /// A reconnect is a new session on the server, so the sequence restarts at zero and the next
    /// command is one. The facing is kept, because it is presentation state the player does not expect
    /// to reset.
    /// </remarks>
    public void Reset() => _sequence = 0;

    /// <summary>Allocates the next monotonic sequence for a UI-initiated command.</summary>
    /// <returns>The sequence the caller must copy into the typed command and its frame.</returns>
    /// <exception cref="InvalidOperationException">The sequence wrapped.</exception>
    /// <remarks>
    /// Movement, attack, hotbar, and item commands are sampled by <see cref="Generate"/>; chat, warp,
    /// shop, party, and trade commands originate in the UI. They share the same session-wide sequence
    /// lane so one acknowledgement retires every command up to and including it. Unlike
    /// <see cref="Generate"/>, this method does not sample or read input; the caller builds the typed
    /// command and the client encoder frames it with this sequence.
    /// </remarks>
    public uint AllocateSequence() => NextSequence();

    private uint NextSequence()
    {
        if (_sequence == uint.MaxValue)
        {
            throw new InvalidOperationException(
                "The client command sequence wrapped; a reconnect must reset it.");
        }

        return ++_sequence;
    }
}
