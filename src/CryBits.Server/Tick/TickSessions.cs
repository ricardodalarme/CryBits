using CryBits.Core.Ids;
using CryBits.Server.Sessions;

namespace CryBits.Server.Ticking;

/// <summary>
/// The active sessions of one tick in identity order, so no result depends on dictionary order.
/// </summary>
internal sealed class TickSessions
{
    private readonly ISessionManager _sessions;

    internal TickSessions(
        ISessionManager sessions)
    {
        _sessions = sessions;
    }

    private readonly List<SessionActor> _sessionScratch = [];

    private SessionActor[] _tickSessions = [];

    private int _tickSessionCount;

    /// <summary>The sessions the last <see cref="InZone"/> found.</summary>
    public List<SessionActor> Found => _sessionScratch;

    /// <summary>Copies the active sessions once per tick, ascending by identity.</summary>
    /// <remarks>
    /// The session manager returns a fresh array on every read, so the tick copies it once and every zone
    /// filters that copy instead of allocating one array per zone.
    /// </remarks>
    internal void Capture()
    {
        var live = _sessions.Sessions;

        if (_tickSessions.Length < live.Count)
        {
            _tickSessions = new SessionActor[Math.Max(live.Count, _tickSessions.Length == 0 ? 16 : _tickSessions.Length * 2)];
        }

        var count = 0;
        foreach (var actor in live)
        {
            if (actor.State == SessionState.Active
                && !actor.HasDisconnected
                && actor.Character is not null
                && !actor.Observer.Zone.IsEmpty)
            {
                _tickSessions[count++] = actor;
            }
        }

        Array.Sort(_tickSessions, 0, count, SessionActorOrder.Instance);
        _tickSessionCount = count;
    }

    /// <summary>Copies the active sessions that observe one zone into the scratch array.</summary>
    /// <remarks>
    /// The session manager is the authority, not the observer registry: a session that just became Active is
    /// replicated on the same tick its observer is registered, and a session that left the zone is dropped by
    /// the zone filter before its builder could encode it.
    /// </remarks>
    internal int InZone(ZoneId zone)
    {
        _sessionScratch.Clear();

        for (var index = 0; index < _tickSessionCount; index++)
        {
            if (_tickSessions[index].Observer.Zone == zone)
            {
                _sessionScratch.Add(_tickSessions[index]);
            }
        }

        return _sessionScratch.Count;
    }

    /// <summary>Orders sessions by ascending identity so replication never depends on dictionary order.</summary>
    internal sealed class SessionActorOrder : IComparer<SessionActor>
    {
        /// <summary>The shared comparer.</summary>
        public static SessionActorOrder Instance { get; } = new();

        /// <inheritdoc />
        public int Compare(SessionActor? x, SessionActor? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            return y is null ? 1 : x.Id.Value.CompareTo(y.Id.Value);
        }
    }
}
