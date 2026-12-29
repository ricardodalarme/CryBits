using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Gameplay.Server.Party;

/// <summary>Tells party members about changes of their party and keeps their rosters current.</summary>
public sealed class PartyNotices
{
    private readonly IPartyObservers _observers;
    private readonly PartyRegistry? _parties;
    private readonly Dictionary<(Guid Session, ZoneId Zone), ulong> _partyRosters = [];
    private readonly Dictionary<ulong, PartyRosterSnapshot> _partyRosterCache = [];
    private readonly List<PartyObserver> _observerScratch = [];
    private readonly HashSet<(Guid Session, ZoneId Zone)> _active = [];
    private readonly List<(Guid Session, ZoneId Zone)> _stale = [];
    private int _droppedChangesSeen;

    /// <summary>Creates the party notice producer.</summary>
    /// <param name="parties">The world-scoped party registry, or <see langword="null"/>.</param>
    /// <param name="observers">The live observers of the host.</param>
    public PartyNotices(PartyRegistry? parties, IPartyObservers observers)
    {
        _parties = parties;
        _observers = observers ?? throw new ArgumentNullException(nameof(observers));
    }

    /// <summary>Drains the party registry's facts and tells every entitled player.</summary>
    public void EmitChanges()
    {
        if (_parties is null)
        {
            return;
        }

        Span<PartyChangeFact> facts = stackalloc PartyChangeFact[PartyRegistry.ChangeCapacity];
        var count = _parties.DrainPendingChanges(facts);

        var droppedChanges = _parties.DroppedChangeCount;
        if (droppedChanges != _droppedChangesSeen)
        {
            if (droppedChanges > _droppedChangesSeen)
            {
                _observers.WarnDroppedChanges(droppedChanges - _droppedChangesSeen, droppedChanges);
            }

            _droppedChangesSeen = droppedChanges;
        }

        for (var index = 0; index < count; index++)
        {
            var fact = facts[index];
            var change = new PartyChangedEvent(fact.Member, fact.Kind, fact.Leader, fact.Tick);

            switch (fact.Kind)
            {
                case PartyChangeKind.Invited:
                    SendPartyEventTo(fact.Member, in change, fact.Tick);
                    break;

                case PartyChangeKind.Declined:
                    SendPartyEventTo(fact.Leader, in change, fact.Tick);
                    SendPartyEventTo(fact.Member, in change, fact.Tick);
                    break;

                case PartyChangeKind.Disbanded:
                    SendPartyEventTo(fact.Member, in change, fact.Tick);
                    break;

                default:
                    if (_parties.TryGetParty(fact.Party, out var view))
                    {
                        for (var memberIndex = 0; memberIndex < view.MemberCount; memberIndex++)
                        {
                            SendPartyEventTo(view.MemberAt(memberIndex), in change, fact.Tick);
                        }
                    }

                    if (fact.Kind is PartyChangeKind.Left or PartyChangeKind.Kicked)
                    {
                        SendPartyEventTo(fact.Member, in change, fact.Tick);
                    }

                    break;
            }
        }
    }

    /// <summary>Pushes every party roster whose membership, names, or vitals changed.</summary>
    /// <param name="tick">The tick the roster represents.</param>
    public void UpdateRosters(Tick tick)
    {
        if (_parties is null)
        {
            return;
        }

        _observerScratch.Clear();
        _observers.Collect(_observerScratch);
        if (_observerScratch.Count == 0)
        {
            _partyRosters.Clear();
            return;
        }

        _partyRosterCache.Clear();
        _active.Clear();
        foreach (var observer in _observerScratch)
        {
            _active.Add((observer.Session, observer.Zone));
        }

        foreach (var entry in _observerScratch)
        {
            if (entry.Character.IsEmpty)
            {
                continue;
            }

            if (!_parties.TryGetParty(entry.Character, out var view))
            {
                _ = _partyRosters.Remove((entry.Session, entry.Zone));
                continue;
            }

            if (!_partyRosterCache.TryGetValue(view.Id.Value, out var snapshot))
            {
                snapshot = BuildPartyRoster(view);
                _partyRosterCache[view.Id.Value] = snapshot;
            }

            var key = (entry.Session, entry.Zone);
            if (_partyRosters.TryGetValue(key, out var previous) && previous == snapshot.Hash)
            {
                continue;
            }

            _partyRosters[key] = snapshot.Hash;
            var roster = new PartyRosterEvent(
                view.Id.Value,
                snapshot.Leader,
                snapshot.Members,
                snapshot.MemberCount,
                tick
            );
            _observers.Send(entry.Character, roster, tick);
        }

        _partyRosterCache.Clear();
        PruneInactive();
    }

    private void PruneInactive()
    {
        if (_partyRosters.Count == 0)
        {
            return;
        }

        _stale.Clear();
        foreach (var key in _partyRosters.Keys)
        {
            if (!_active.Contains(key))
            {
                _stale.Add(key);
            }
        }

        foreach (var key in _stale)
        {
            _ = _partyRosters.Remove(key);
        }
    }

    private PartyRosterSnapshot BuildPartyRoster(in PartyView view)
    {
        Span<byte> keyBytes = stackalloc byte[16];
        var members = default(PartyMemberList);
        var hash = Mix(0xcbf29ce484222325UL, view.Id.Value);

        for (var index = 0; index < view.MemberCount; index++)
        {
            var member = view.MemberAt(index);
            var name = default(FixedString64);
            var hp = 0;
            var maxHp = 0;

            if (_observers.TryReadMember(member, out var liveName, out var liveHp, out var liveMaxHp))
            {
                name = liveName;
                hp = liveHp;
                maxHp = liveMaxHp;
                _parties!.Remember(member, name);
            }
            else
            {
                name = _parties!.NameOf(member);
            }

            members[index] = new PartyMemberState(member, name, hp, maxHp);

            _ = member.Value.TryWriteBytes(keyBytes);
            for (var byteIndex = 0; byteIndex < keyBytes.Length; byteIndex++)
            {
                hash = Mix(hash, keyBytes[byteIndex]);
            }

            var nameBytes = name.AsSpan();
            for (var byteIndex = 0; byteIndex < nameBytes.Length; byteIndex++)
            {
                hash = Mix(hash, nameBytes[byteIndex]);
            }

            hash = Mix(hash, (uint)hp);
            hash = Mix(hash, (uint)maxHp);
        }

        _ = view.Leader.Value.TryWriteBytes(keyBytes);
        for (var byteIndex = 0; byteIndex < keyBytes.Length; byteIndex++)
        {
            hash = Mix(hash, keyBytes[byteIndex]);
        }

        return new PartyRosterSnapshot(view.Leader, members, view.MemberCount, hash);
    }

    private void SendPartyEventTo(EntityKey member, in PartyChangedEvent change, Tick tick) =>
        _observers.Send(member, in change, tick);

    private static ulong Mix(ulong hash, ulong value) => unchecked((hash ^ value) * 1099511628211UL);

    private readonly record struct PartyRosterSnapshot(
        EntityKey Leader,
        PartyMemberList Members,
        int MemberCount,
        ulong Hash
    );
}
