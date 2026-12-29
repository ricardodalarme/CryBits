using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Server.Options;
using CryBits.Simulation.Buffers;

namespace CryBits.Server.Sessions.Commands;

/// <summary>The per-session sequence, budget, and saturation state.</summary>
internal sealed class SessionIngressState
{
    private const int ChannelCount = 4;

    private readonly Dictionary<ushort, (long Second, int Count)> _sent = [];
    private readonly uint[] _lastSequence = new uint[ChannelCount];

    /// <summary>The movement inputs and duplicate tracking of this session.</summary>
    public MovementState Movement { get; } = new();

    public bool TryCount(CommandPolicy policy, long second)
    {
        var (last, count) = _sent.GetValueOrDefault(policy.Command);
        count = last == second ? count : 0;
        if (count >= policy.PerSecond)
        {
            return false;
        }

        _sent[policy.Command] = (second, count + 1);
        return true;
    }

    public int Tokens { get; private set; }

    public int Remainder { get; private set; }

    public int SaturatedTicks { get; set; }

    /// <summary>Refills the token bucket for one tick.</summary>
    public void Refill(ServerIngressOptions options, int hertz)
    {
        var tokens = options.CommandsPerSecond / hertz;
        Remainder += options.CommandsPerSecond % hertz;

        if (Remainder >= hertz)
        {
            Remainder -= hertz;
            tokens++;
        }

        Tokens = Math.Min(options.BurstCapacity, Tokens + tokens);
    }

    /// <summary>Spends one token, or reports that the session is over its budget.</summary>
    public bool TryConsumeToken()
    {
        if (Tokens <= 0)
        {
            return false;
        }

        Tokens--;
        return true;
    }

    /// <summary>Advances the per-channel sequence, rejecting a zero, duplicate, or regressed frame.</summary>
    public bool TryAdvanceSequence(int channelIndex, uint sequence)
    {
        if (sequence == 0 || (uint)channelIndex >= (uint)_lastSequence.Length)
        {
            return false;
        }

        if (sequence <= _lastSequence[channelIndex])
        {
            return false;
        }

        _lastSequence[channelIndex] = sequence;
        return true;
    }
}

/// <summary>The movement state of one session.</summary>
internal sealed class MovementState
{
    public Queue<PendingMove> PendingMoves { get; } = new();

    public CommandBuffer MoveScratch { get; } = new();

    public uint LastMoveSequence { get; set; }

    public ZoneId MoveZone { get; set; }
}

/// <summary>What one command produced.</summary>
internal enum CommandOutcome
{
    /// <summary>The typed command was appended.</summary>
    Accepted = 0,

    /// <summary>The command was rejected and the session kept its state.</summary>
    Rejected = 1,

    /// <summary>The frame could not be decoded and the command was rejected.</summary>
    DecodeFailed = 2,

    /// <summary>The session was closed because it could not command.</summary>
    SessionInvalid = 3,

    /// <summary>A keyframe request was routed to the replication host.</summary>
    KeyframeRequested = 4,

    /// <summary>A duplicate or stale movement input was ignored without a rejection.</summary>
    Ignored = 5,
}

/// <summary>One validated movement input waiting for a tick boundary slot.</summary>
/// <param name="Zone">The zone the input belongs to.</param>
/// <param name="Command">The typed movement command.</param>
internal readonly record struct PendingMove(ZoneId Zone, MoveCommand Command);
