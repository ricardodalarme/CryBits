using System.Diagnostics.CodeAnalysis;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication.Events;

namespace CryBits.Server.Replication;

/// <summary>
/// The replication state of every observed session, found by session or by character.
/// </summary>
public sealed class ObserverDirectory
{
    private readonly Dictionary<SessionId, ServerObserverReplication> _bySession = [];
    private readonly Dictionary<EntityKey, ServerObserverReplication> _byKey = [];

    /// <summary>The number of observers the tick currently replicates.</summary>
    public int Count => _bySession.Count;

    internal IEnumerable<SessionId> Sessions => _bySession.Keys;

    internal Dictionary<SessionId, ServerObserverReplication>.ValueCollection Values => _bySession.Values;

    internal ServerObserverReplication this[SessionId session] => _bySession[session];

    /// <summary>Returns the per-observer event emitter of a session.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="emitter">The emitter when the session is replicated.</param>
    /// <returns><see langword="true"/> when the session has an observer.</returns>
    public bool TryGetEmitter(SessionId session, [NotNullWhen(true)] out GameplayEventEmitter? emitter)
    {
        if (_bySession.TryGetValue(session, out var entry))
        {
            emitter = entry.Emitter;
            return true;
        }

        emitter = null;
        return false;
    }

    internal bool TryGetValue(SessionId session, out ServerObserverReplication entry) =>
        _bySession.TryGetValue(session, out entry!);

    internal void Add(ServerObserverReplication entry)
    {
        _bySession[entry.Session] = entry;
        _byKey[entry.CharacterKey] = entry;
    }

    internal bool Remove(SessionId session, out ServerObserverReplication entry)
    {
        if (!_bySession.Remove(session, out entry!))
        {
            return false;
        }

        if (_byKey.TryGetValue(entry.CharacterKey, out var mapped) && mapped.Session == entry.Session)
        {
            _byKey.Remove(entry.CharacterKey);
        }

        return true;
    }

    /// <summary>Finds the live observer of one durable character identity.</summary>
    /// <param name="member">The durable identity to find.</param>
    /// <param name="entry">The observer entry when one exists.</param>
    /// <returns><see langword="true"/> when the character is observed by a live session.</returns>
    internal bool TryFind(EntityKey member, [NotNullWhen(true)] out ServerObserverReplication? entry)
    {
        if (_byKey.TryGetValue(member, out var candidate) && candidate.Observer is not null)
        {
            entry = candidate;
            return true;
        }

        entry = null;
        return false;
    }

    /// <summary>Finds the session that owns an acting entity handle.</summary>
    /// <param name="actor">The acting handle a rejection fact names.</param>
    /// <param name="session">The owning session when the handle is observed.</param>
    /// <returns><see langword="true"/> when an observer owns the handle.</returns>
    /// <remarks>
    /// The lookup is a scan of the live observers, which is bounded by the session count and only runs for a
    /// rejection. It keeps the rejection sink free of a second session index that could drift from the
    /// observer registry.
    /// </remarks>
    internal bool TryFindSession(EntityHandle actor, out SessionId session)
    {
        if (!actor.IsNone)
        {
            SessionId? found = null;

            foreach (var pair in _bySession)
            {
                if (pair.Value.LocalPlayer != actor)
                {
                    continue;
                }

                if (found is null || pair.Key.Value.CompareTo(found.Value.Value) < 0)
                {
                    found = pair.Key;
                }
            }

            if (found is { } owner)
            {
                session = owner;
                return true;
            }
        }

        session = default;
        return false;
    }
}
