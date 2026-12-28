using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Party;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication.Events;
using CryBits.Server.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Replication;

/// <summary>
/// Tells party members about changes of their party and keeps their rosters current.
/// </summary>
internal sealed class PartyReplication
{
    private readonly IWorldRuntime _world;
    private readonly ObserverDirectory _observers;
    private readonly PartyRegistry? _parties;
    private readonly EventRouter _router;
    private readonly ILogger _logger;

    internal PartyReplication(
        IWorldRuntime world,
        ObserverDirectory observers,
        PartyRegistry? parties,
        EventRouter router,
        ILogger logger
    )
    {
        _world = world;
        _observers = observers;
        _parties = parties;
        _router = router;
        _logger = logger;
    }

    private readonly Dictionary<SessionId, ulong> _partyRosters = [];

    private readonly Dictionary<ulong, PartyRosterSnapshot> _partyRosterCache = [];

    private int _partyDroppedChangesSeen;

    /// <summary>Forgets what a session was told, so it is told again.</summary>
    public void Forget(SessionId session) => _partyRosters.Remove(session);

    /// <summary>Drains the party registry's facts and tells every entitled player.</summary>
    internal void EmitChanges()
    {
        if (_parties is null)
        {
            return;
        }

        Span<PartyChangeFact> facts = stackalloc PartyChangeFact[PartyRegistry.ChangeCapacity];
        var count = _parties.DrainPendingChanges(facts);

        var droppedChanges = _parties.DroppedChangeCount;
        if (droppedChanges != _partyDroppedChangesSeen)
        {
            if (droppedChanges > _partyDroppedChangesSeen)
            {
                _logger.LogWarning(
                    "The party change ring dropped {DroppedCount} fact(s) before the drain ({TotalDroppedCount} total); some party transition notifications were lost.",
                    droppedChanges - _partyDroppedChangesSeen,
                    droppedChanges
                );
            }

            _partyDroppedChangesSeen = droppedChanges;
        }

        for (var index = 0; index < count; index++)
        {
            var fact = facts[index];
            var change = new PartyChangedEvent(fact.Member, fact.Kind, fact.Leader, fact.Tick);

            switch (fact.Kind)
            {
                case PartyChangeKind.Invited:
                    SendPartyEventTo(fact.Member, in change);
                    break;

                case PartyChangeKind.Declined:
                    SendPartyEventTo(fact.Leader, in change);
                    SendPartyEventTo(fact.Member, in change);
                    break;

                case PartyChangeKind.Disbanded:
                    SendPartyEventTo(fact.Member, in change);
                    break;

                default:
                    if (_parties.TryGetParty(fact.Party, out var view))
                    {
                        for (var memberIndex = 0; memberIndex < view.MemberCount; memberIndex++)
                        {
                            SendPartyEventTo(view.MemberAt(memberIndex), in change);
                        }
                    }

                    if (fact.Kind is PartyChangeKind.Left or PartyChangeKind.Kicked)
                    {
                        SendPartyEventTo(fact.Member, in change);
                    }

                    break;
            }
        }
    }

    /// <summary>Pushes every party roster whose membership, names, or vitals changed.</summary>
    /// <param name="tick">The tick the roster represents.</param>
    /// <remarks>
    /// The roster content of one party is the same for every member, so it is built and fingerprinted once
    /// per party per tick and shared across its observers. Each observer still keeps the last fingerprint
    /// it was sent, which is what avoids re-sending an unchanged roster.
    /// </remarks>
    internal void UpdateRosters(Tick tick)
    {
        if (_parties is null || _observers.Count == 0)
        {
            return;
        }

        _partyRosterCache.Clear();

        foreach (var entry in _observers.Values)
        {
            if (entry.Observer is null || entry.CharacterKey.IsEmpty)
            {
                continue;
            }

            if (!_parties.TryGetParty(entry.CharacterKey, out var view))
            {
                // The observer is no longer in a party: forget its fingerprint so a later party starts
                // with a clean slate. The membership change fact already cleared the client window.
                _partyRosters.Remove(entry.Session);
                continue;
            }

            if (!_partyRosterCache.TryGetValue(view.Id.Value, out var snapshot))
            {
                snapshot = BuildPartyRoster(view);
                _partyRosterCache[view.Id.Value] = snapshot;
            }

            if (_partyRosters.TryGetValue(entry.Session, out var previous) && previous == snapshot.Hash)
            {
                continue;
            }

            _partyRosters[entry.Session] = snapshot.Hash;
            var roster = new PartyRosterEvent(
                view.Id.Value,
                snapshot.Leader,
                snapshot.Members,
                snapshot.MemberCount,
                tick
            );
            _router.Offer(entry, in roster, tick);
        }

        _partyRosterCache.Clear();
    }

    /// <summary>Builds the roster payload and fingerprint of one party.</summary>
    /// <param name="view">The party's immutable roster view.</param>
    /// <returns>The roster members, leader, and fingerprint shared by every observer of the party.</returns>
    private PartyRosterSnapshot BuildPartyRoster(in PartyView view)
    {
        Span<byte> keyBytes = stackalloc byte[16];
        var members = default(PartyMemberList);
        var hash = Mix(0xcbf29ce484222325UL, view.Id.Value);

        for (var index = 0; index < view.MemberCount; index++)
        {
            var member = view.MemberAt(index);
            var name = default(Core.Collections.FixedString64);
            var hp = 0;
            var maxHp = 0;

            if (
                _observers.TryFind(member, out var memberEntry)
                && _world.FindZone(memberEntry.Zone) is { } zone
                && zone.World.Entities.IsAlive(memberEntry.LocalPlayer)
                && zone.World.Has<PlayerProfile>(memberEntry.LocalPlayer)
                && zone.World.Has<Gameplay.Shared.Vitals.VitalPools>(memberEntry.LocalPlayer)
            )
            {
                name = zone.World.Read<PlayerProfile>(memberEntry.LocalPlayer).Name;
                var vitals = zone.World.Read<Gameplay.Shared.Vitals.VitalPools>(memberEntry.LocalPlayer);
                hp = vitals.Hp;
                maxHp = vitals.MaxHp;
                _parties!.Remember(member, name);
            }
            else
            {
                // Away: the name it had, and no health.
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

    /// <summary>Sends one party transition to a member's live observer, if it has one.</summary>
    /// <param name="member">The durable identity of the member.</param>
    /// <param name="change">The transition fact.</param>
    private void SendPartyEventTo(EntityKey member, in PartyChangedEvent change)
    {
        if (_observers.TryFind(member, out var entry))
        {
            _router.Offer(entry, in change, change.Tick);
        }
    }

    /// <summary>Mixes one value into a roster fingerprint.</summary>
    internal static ulong Mix(ulong hash, ulong value) => unchecked((hash ^ value) * 1099511628211UL);

    /// <summary>The shared roster payload and fingerprint of one party on one tick.</summary>
    /// <param name="Leader">The party leader.</param>
    /// <param name="Members">The inline roster entries.</param>
    /// <param name="MemberCount">The number of valid entries.</param>
    /// <param name="Hash">The fingerprint of membership, leader, names, and vitals.</param>
    private readonly record struct PartyRosterSnapshot(
        EntityKey Leader,
        PartyMemberList Members,
        int MemberCount,
        ulong Hash
    );
}
