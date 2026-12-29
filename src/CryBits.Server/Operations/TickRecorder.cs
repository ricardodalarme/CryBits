using System.Text;
using System.Text.Json;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Records;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;
using CryBits.Simulation.State;

namespace CryBits.Server.Operations;

/// <summary>
/// Writes what a development server's simulation received, one JSON line each, so the run can be played again.
/// Everything here runs on the tick thread; each line reaches the file at once, so a killed server keeps it.
/// </summary>
public sealed class TickRecorder : IDisposable, IPlayerRecordingSink
{
    /// <summary>A hash is written this often, and after every tick that received something.</summary>
    public const int HashEveryTicks = 30;

    private readonly StreamWriter _output;
    private readonly HashSet<Guid> _joined = [];
    private long _tick;
    private bool _eventful;
    private bool _started;

    /// <summary>Starts a new file.</summary>
    /// <param name="path">The file to write.</param>
    public TickRecorder(string path)
    {
        _output = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
    }

    /// <summary>Returns a command source that records what the tick takes from <paramref name="source"/>.</summary>
    /// <param name="source">The real queue.</param>
    public ISessionCommandSource Record(ISessionCommandSource source) => new Source(this, source);

    internal void BeginTick(Tick tick, SavedStates states)
    {
        _tick = tick.Value;
        _eventful = false;

        // A replay starts from the state this run started with.
        if (!_started)
        {
            _started = true;
            foreach (var state in states.Values)
            {
                Write(new RecordedState(_tick, state.Key, state.Data));
            }
        }
    }

    internal void Day(int day) => Write(new RecordedDay(_tick, day));

    void IPlayerRecordingSink.Joined(SessionId session, CharacterRecord character) => Joined(session, character);

    void IPlayerRecordingSink.Left(SessionId session) => Left(session);

    internal void Joined(SessionId session, CharacterRecord character)
    {
        _joined.Add(session.Value);
        Write(
            new RecordedJoin(
                _tick,
                session.Value,
                character.AccountId,
                character.Id,
                character.NameDisplay,
                CharacterStateJson.Serialize(character.State)
            )
        );
    }

    internal void Left(SessionId session)
    {
        if (_joined.Remove(session.Value))
        {
            Write(new RecordedLeave(_tick, session.Value));
        }
    }

    internal void EndTick(IReadOnlyList<ZoneTickPlan> zones, SavedStates states)
    {
        if (_eventful || _tick % HashEveryTicks == 0)
        {
            Write(new RecordedHash(_tick, ZoneStateHash.Compute(zones, states)));
        }
    }

    /// <inheritdoc />
    public void Dispose() => _output.Dispose();

    private void Write(RecordingEvent happened)
    {
        _eventful |= happened is not (RecordedHash or RecordedState);
        _output.WriteLine(JsonSerializer.Serialize(happened, RecordingEvent.Json));
    }

    private sealed class Source(TickRecorder recorder, ISessionCommandSource inner) : ISessionCommandSource
    {
        public int Capacity => inner.Capacity;

        public int Count => inner.Count;

        public IReadOnlyCollection<SessionId> QueuedSessions => inner.QueuedSessions;

        public int Remove(SessionId sessionId) => inner.Remove(sessionId);

        public bool TryDequeue(out SessionCommand command) => Keep(inner.TryDequeue(out command), command);

        public bool TryDequeue(SessionId sessionId, out SessionCommand command) =>
            Keep(inner.TryDequeue(sessionId, out command), command);

        public ValueTask<SessionCommand?> ReadAsync(CancellationToken cancellationToken = default) =>
            inner.ReadAsync(cancellationToken);

        public ValueTask<SessionCommand?> ReadAsync(
            SessionId sessionId,
            CancellationToken cancellationToken = default
        ) => inner.ReadAsync(sessionId, cancellationToken);

        private bool Keep(bool taken, in SessionCommand command)
        {
            if (taken)
            {
                recorder.Write(
                    new RecordedCommand(
                        recorder._tick,
                        command.SessionId.Value,
                        (int)command.Channel,
                        command.Sequence,
                        command.Payload.ToArray()
                    )
                );
            }

            return taken;
        }
    }
}
