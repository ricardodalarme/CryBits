using System.Buffers;
using System.Text;
using System.Text.Json;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Party;
using CryBits.Simulation.State;

namespace CryBits.Gameplay.Server.Party;

/// <summary>
/// The authoritative party aggregate of the world coordinator.
/// </summary>
/// <remarks>
/// <para>
/// Party membership is cross-zone, so every member is identified by the durable
/// <see cref="EntityKey"/> and never by a zone-local <see cref="EntityHandle"/>. The registry owns the
/// roster, the invites, and the presence of each member; a zone never carries a party component.
/// </para>
/// <para>
/// The registry is deterministic and allocation-free once constructed. Parties, invites, change facts,
/// and pending writes live in fixed pools sized at construction; a mutation walks those pools in a fixed
/// order with no LINQ, no dictionary, no randomness, and no wall clock. Time is always the
/// <see cref="Tick"/> the caller passes in, which the global-domain system takes from the tick context.
/// </para>
/// <para>
/// Invariants the registry maintains:
/// </para>
/// <list type="bullet">
/// <item><description>A member belongs to at most one party; an invite never creates a second membership.</description></item>
/// <item><description>A party that would fall below two members is dissolved instead of left as a party of one.</description></item>
/// <item><description>The roster is kept in join order; a leader change never reorders it.</description></item>
/// <item><description>An invite expires deterministically after <see cref="PartyRules.InviteExpiryTicks"/> ticks.</description></item>
/// <item><description>A party whose leader has been offline beyond <see cref="PartyRules.LeaderOfflineGraceTicks"/> is dissolved at a maintenance tick.</description></item>
/// </list>
/// <para>
/// The registry records a <see cref="PartyChangeFact"/> per membership change, drained by the coordinator,
/// never by a zone system: see <see cref="PendingChanges"/>. It is saved as <see cref="ISavedState"/>:
/// parties and their members survive a restart, invites do not. A member stays one while offline, and
/// leaves by leaving, being removed, or having the character deleted.
/// </para>
/// </remarks>
public sealed class PartyRegistry : IPartyQuery, ISavedState, ITickUndo
{
    /// <summary>The hard bound on party size, matching the inline roster storage.</summary>
    public const int MaxMembers = 8;

    /// <summary>The number of concurrent parties the registry holds.</summary>
    public const int PartyCapacity = 64;

    /// <summary>The number of concurrent pending invites the registry holds.</summary>
    public const int InviteCapacity = 128;

    /// <summary>The number of undrained change facts the registry buffers.</summary>
    /// <remarks>
    /// A single tick can dissolve every party at full size, recording one
    /// <see cref="PartyChangeKind.Disbanded"/> fact per member (<see cref="PartyCapacity"/> x
    /// <see cref="MaxMembers"/>, 512 facts), and can also record invite and command transitions beside it.
    /// The ring is sized above that worst case so a coordinate drain never drops a fact in a normal tick.
    /// </remarks>
    public const int ChangeCapacity = 1024;

    /// <summary>The key the parties are saved under.</summary>
    public const string SavedKey = "rpg.parties";

    /// <summary>The default seed of the party identity counter.</summary>
    public const ulong DefaultIdSeed = 1;
    private readonly PartyRecord[] _parties = new PartyRecord[PartyCapacity];
    private readonly InviteRecord[] _invites = new InviteRecord[InviteCapacity];
    private readonly PartyChangeFact[] _changes = new PartyChangeFact[ChangeCapacity];
    private ulong _nextPartyId;
    private Marked? _marked;
    private bool _marking;
    private bool _preserved;

    /// <summary>Initializes an empty registry.</summary>
    /// <param name="rules">The party tunables.</param>
    /// <param name="idSeed">
    /// The first party identity value. The coordinator passes a value derived from the world seed so a
    /// replay allocates the same identities; zero starts at <see cref="DefaultIdSeed"/>.
    /// </param>
    public PartyRegistry(PartyRules rules, ulong idSeed = DefaultIdSeed)
    {
        Rules = rules;
        _nextPartyId = idSeed == 0 ? DefaultIdSeed : idSeed;
    }

    /// <summary>Gets the tunables the registry applies.</summary>
    public PartyRules Rules { get; }

    /// <summary>Gets the number of active parties.</summary>
    public int ActivePartyCount
    {
        get
        {
            var count = 0;
            for (var index = 0; index < PartyCapacity; index++)
            {
                if (_parties[index].Active)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Gets the number of outstanding, unexpired invites.</summary>
    public int PendingInviteCount
    {
        get
        {
            var count = 0;
            for (var index = 0; index < InviteCapacity; index++)
            {
                if (_invites[index].Active)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Gets the change facts recorded since the last <see cref="ClearPendingChanges"/>, in recording order.
    /// </summary>
    /// <remarks>
    /// The span is a view over the registry's storage: it is valid until the next mutation, drain, or clear.
    /// </remarks>
    public ReadOnlySpan<PartyChangeFact> PendingChanges => _changes.AsSpan(0, PendingChangeCount);

    /// <summary>Gets the number of undrained change facts.</summary>
    public int PendingChangeCount { get; private set; }

    /// <summary>
    /// Gets the number of change facts dropped because the fact ring was full before a drain.
    /// </summary>
    /// <remarks>
    /// A non-zero value means the host did not drain per tick and lost transition facts. The roster stays
    /// authoritative; only the notification stream lost an entry, so the host must drain every tick and can
    /// alarm on this counter.
    /// </remarks>
    public int DroppedChangeCount { get; private set; }

    /// <summary>Gets a counter that changes whenever the registry records a membership change.</summary>
    /// <remarks>
    /// The host compares this value against the last one it applied to an observer's interest state, so a
    /// tick whose party membership did not change does not rebuild the observer's party key set.
    /// </remarks>
    public int Revision { get; private set; }

    /// <inheritdoc />
    public bool TryGetParty(EntityKey member, out PartyView party)
    {
        if (TryFindPartyOf(member, out var index))
        {
            party = BuildView(index);
            return true;
        }

        party = default;
        return false;
    }

    /// <inheritdoc />
    public int CopyPartyMembers(EntityKey member, Span<EntityKey> destination)
    {
        if (destination.Length == 0 || !TryFindPartyOf(member, out var index))
        {
            return 0;
        }

        var record = _parties[index];
        var count = Math.Min(record.MemberCount, destination.Length);

        for (var slot = 0; slot < count; slot++)
        {
            destination[slot] = record.Members[slot].Key;
        }

        return count;
    }

    /// <summary>Reads one party roster by its identity.</summary>
    /// <param name="party">The party identity.</param>
    /// <param name="view">The immutable roster view when the party is active.</param>
    /// <returns><see langword="true"/> when an active party has the identity.</returns>
    /// <remarks>
    /// A coordinator drains a leave, kick, or disband fact for a member that is no longer on the roster,
    /// then uses this overload to notify the remaining members of the new leader or the dissolution.
    /// </remarks>
    public bool TryGetParty(PartyId party, out PartyView view)
    {
        for (var index = 0; index < PartyCapacity; index++)
        {
            if (_parties[index].Active && _parties[index].Id.Equals(party))
            {
                view = BuildView(index);
                return true;
            }
        }

        view = default;
        return false;
    }

    /// <summary>Finds the party a durable member belongs to.</summary>
    /// <param name="member">The durable member identity.</param>
    /// <param name="party">The party identity, or <see cref="PartyId.Empty"/> when the member belongs to none.</param>
    /// <returns><see langword="true"/> when the member belongs to a party.</returns>
    public bool TryGetPartyId(EntityKey member, out PartyId party)
    {
        if (TryFindPartyOf(member, out var index))
        {
            party = _parties[index].Id;
            return true;
        }

        party = PartyId.Empty;
        return false;
    }

    /// <summary>Invites a player into the actor's party, or into a party the actor will lead.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the inviting player.</param>
    /// <param name="target">The durable identity of the invited player.</param>
    /// <param name="failure"><see cref="PartyFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the invite is outstanding.</returns>
    /// <remarks>
    /// An actor outside a party may invite: the party is created when the target accepts, which keeps a
    /// declined invite from creating an empty aggregate. An actor inside a party must be its leader, and
    /// the party must have room. A target that already belongs to a party, or already holds an invite, is
    /// rejected without a write.
    /// </remarks>
    public bool TryInvite(Tick tick, EntityKey actor, EntityKey target, out PartyFailure failure)
    {
        failure = PartyFailure.InvalidTarget;

        if (actor.IsEmpty || target.IsEmpty || actor.Equals(target))
        {
            return false;
        }

        var actorParty = PartyId.Empty;

        if (TryFindPartyOf(actor, out var index))
        {
            var party = _parties[index];

            if (!party.Leader.Equals(actor))
            {
                failure = PartyFailure.NotLeader;
                return false;
            }

            if (party.MemberCount >= Rules.SizeLimit)
            {
                failure = PartyFailure.PartyFull;
                return false;
            }

            actorParty = party.Id;
        }

        if (TryFindPartyOf(target, out _))
        {
            failure = PartyFailure.TargetInParty;
            return false;
        }

        if (TryFindInvite(target, out _))
        {
            failure = PartyFailure.InvitePending;
            return false;
        }

        if (!TryReserveInvite(out var invite))
        {
            failure = PartyFailure.RegistryFull;
            return false;
        }

        Preserve();
        _invites[invite] = new InviteRecord
        {
            Actor = actor,
            Target = target,
            ExpiryTick = ExpiryTick(tick, Rules.InviteExpiryTicks),
            Active = true,
        };

        Record(new PartyChangeFact(target, actorParty, actor, PartyChangeKind.Invited, tick));
        failure = PartyFailure.None;
        return true;
    }

    /// <summary>Accepts the invite a leader sent, creating the party when the leader had none.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="leader">The durable identity of the inviting leader.</param>
    /// <param name="member">The durable identity of the accepting player.</param>
    /// <param name="failure"><see cref="PartyFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the membership was created.</returns>
    public bool TryAccept(Tick tick, EntityKey leader, EntityKey member, out PartyFailure failure)
    {
        failure = PartyFailure.InvalidTarget;

        if (leader.IsEmpty || member.IsEmpty || leader.Equals(member))
        {
            return false;
        }

        if (!TryFindInvite(leader, member, out var inviteIndex))
        {
            failure = PartyFailure.NoInvite;
            return false;
        }

        var invite = _invites[inviteIndex];
        Preserve();

        if (tick.Value >= invite.ExpiryTick)
        {
            _invites[inviteIndex] = default;
            failure = PartyFailure.InviteExpired;
            return false;
        }

        if (TryFindPartyOf(member, out _))
        {
            _invites[inviteIndex] = default;
            failure = PartyFailure.TargetInParty;
            return false;
        }

        PartyId partyId;
        int partyIndex;

        if (TryFindPartyOf(leader, out var existing))
        {
            var party = _parties[existing];

            if (!party.Leader.Equals(leader))
            {
                failure = PartyFailure.NotLeader;
                return false;
            }

            if (party.MemberCount >= Rules.SizeLimit)
            {
                failure = PartyFailure.PartyFull;
                return false;
            }

            partyIndex = existing;
            partyId = party.Id;
        }
        else
        {
            partyIndex = ReserveParty(out partyId);
            if (partyIndex < 0)
            {
                failure = PartyFailure.RegistryFull;
                return false;
            }

            _parties[partyIndex].Leader = leader;
            _parties[partyIndex].Members[0] = new MemberState { Key = leader };
            _parties[partyIndex].MemberCount = 1;

            Record(new PartyChangeFact(leader, partyId, leader, PartyChangeKind.Joined, tick));
        }

        var record = _parties[partyIndex];
        record.Members[record.MemberCount] = new MemberState { Key = member };
        record.MemberCount++;
        _parties[partyIndex] = record;

        _invites[inviteIndex] = default;
        Record(new PartyChangeFact(member, partyId, record.Leader, PartyChangeKind.Joined, tick));
        failure = PartyFailure.None;
        return true;
    }

    /// <summary>Declines an outstanding invitation addressed to a player.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="target">The durable identity of the invited player.</param>
    /// <param name="failure"><see cref="PartyFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when an invitation was removed.</returns>
    /// <remarks>
    /// Declining never creates a party and never moves membership. An expired invitation is removed and
    /// reported as <see cref="PartyFailure.InviteExpired"/> instead of silently accepted as a decline.
    /// </remarks>
    public bool TryDecline(Tick tick, EntityKey target, out PartyFailure failure)
    {
        failure = PartyFailure.NoInvite;

        if (target.IsEmpty)
        {
            failure = PartyFailure.InvalidTarget;
            return false;
        }

        if (!TryFindInvite(target, out var index))
        {
            return false;
        }

        var invite = _invites[index];
        Preserve();

        if (tick.Value >= invite.ExpiryTick)
        {
            _invites[index] = default;
            failure = PartyFailure.InviteExpired;
            return false;
        }

        _invites[index] = default;
        var party = TryGetPartyId(invite.Actor, out var actorParty) ? actorParty : PartyId.Empty;
        Record(new PartyChangeFact(target, party, invite.Actor, PartyChangeKind.Declined, tick));
        failure = PartyFailure.None;
        return true;
    }

    /// <summary>Removes a member from its party, transferring leadership or dissolving a party of one.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="member">The durable identity of the leaving member.</param>
    /// <param name="failure"><see cref="PartyFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the membership was removed.</returns>
    public bool TryLeave(Tick tick, EntityKey member, out PartyFailure failure)
    {
        failure = PartyFailure.NotInParty;

        if (!TryFindPartyOf(member, out var index))
        {
            return false;
        }

        RemoveMember(index, member, tick, PartyChangeKind.Left);
        failure = PartyFailure.None;
        return true;
    }

    /// <summary>Removes another member from the party the actor leads.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the leader.</param>
    /// <param name="member">The durable identity of the member to remove.</param>
    /// <param name="failure"><see cref="PartyFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the membership was removed.</returns>
    public bool TryKick(Tick tick, EntityKey actor, EntityKey member, out PartyFailure failure)
    {
        failure = PartyFailure.NotInParty;

        if (actor.IsEmpty || member.IsEmpty || actor.Equals(member))
        {
            failure = PartyFailure.InvalidTarget;
            return false;
        }

        if (!TryFindPartyOf(actor, out var index))
        {
            return false;
        }

        var party = _parties[index];
        if (!party.Leader.Equals(actor))
        {
            failure = PartyFailure.NotLeader;
            return false;
        }

        if (!party.Contains(member))
        {
            failure = PartyFailure.UnknownMember;
            return false;
        }

        RemoveMember(index, member, tick, PartyChangeKind.Kicked);
        failure = PartyFailure.None;
        return true;
    }

    /// <summary>Disbands the party the actor leads.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the leader.</param>
    /// <param name="failure"><see cref="PartyFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when the party was dissolved.</returns>
    public bool TryDisband(Tick tick, EntityKey actor, out PartyFailure failure)
    {
        failure = PartyFailure.NotInParty;

        if (!TryFindPartyOf(actor, out var index))
        {
            return false;
        }

        if (!_parties[index].Leader.Equals(actor))
        {
            failure = PartyFailure.NotLeader;
            return false;
        }

        Dissolve(index, tick);
        failure = PartyFailure.None;
        return true;
    }

    /// <summary>Transfers leadership to another member of the actor's party.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <param name="actor">The durable identity of the current leader.</param>
    /// <param name="member">The durable identity of the new leader.</param>
    /// <param name="failure"><see cref="PartyFailure.None"/> on success; otherwise the rejection reason.</param>
    /// <returns><see langword="true"/> when leadership moved.</returns>
    public bool TryChangeLeader(Tick tick, EntityKey actor, EntityKey member, out PartyFailure failure)
    {
        failure = PartyFailure.NotInParty;

        if (actor.IsEmpty || member.IsEmpty || actor.Equals(member))
        {
            failure = PartyFailure.InvalidTarget;
            return false;
        }

        if (!TryFindPartyOf(actor, out var index))
        {
            return false;
        }

        var party = _parties[index];
        if (!party.Leader.Equals(actor))
        {
            failure = PartyFailure.NotLeader;
            return false;
        }

        if (!party.Contains(member))
        {
            failure = PartyFailure.UnknownMember;
            return false;
        }

        Preserve();
        _parties[index].Leader = member;
        Record(new PartyChangeFact(member, party.Id, member, PartyChangeKind.LeaderChanged, tick));
        failure = PartyFailure.None;
        return true;
    }

    /// <summary>Keeps what a member is called, so that the party can still name it while it is away.</summary>
    /// <param name="member">The durable identity of the member.</param>
    /// <param name="name">The character name.</param>
    public void Remember(EntityKey member, FixedString64 name)
    {
        if (
            name.IsEmpty
            || !TryFindPartyOf(member, out var index)
            || !TryFindMember(index, member, out var slot)
            || _parties[index].Members[slot].Name.Equals(name)
        )
        {
            return;
        }

        Preserve();
        _parties[index].Members[slot].Name = name;
        Revision++;
    }

    /// <summary>Gets the name last kept for a member, or an empty one.</summary>
    /// <param name="member">The durable identity of the member.</param>
    public FixedString64 NameOf(EntityKey member) =>
        TryFindPartyOf(member, out var index) && TryFindMember(index, member, out var slot)
            ? _parties[index].Members[slot].Name
            : default;

    /// <summary>Marks a member as online, clearing its offline grace timer.</summary>
    /// <param name="member">The durable identity of the member.</param>
    /// <returns><see langword="true"/> when the member belongs to a party.</returns>
    public bool SetOnline(EntityKey member)
    {
        if (!TryFindPartyOf(member, out var index) || !TryFindMember(index, member, out var slot))
        {
            return false;
        }

        if (_parties[index].Members[slot].Offline)
        {
            Preserve();
        }

        _parties[index].Members[slot].Offline = false;
        _parties[index].Members[slot].OfflineSinceTick = 0;
        return true;
    }

    /// <summary>Marks a member as offline, starting the leader grace timer.</summary>
    /// <param name="member">The durable identity of the member.</param>
    /// <param name="tick">The authoritative tick of the disconnect.</param>
    /// <returns><see langword="true"/> when the member belongs to a party.</returns>
    /// <remarks>
    /// The timer starts once: a repeated disconnect at a later tick does not extend the grace period, so a
    /// flapping session cannot keep a party alive forever.
    /// </remarks>
    public bool SetOffline(EntityKey member, Tick tick)
    {
        if (!TryFindPartyOf(member, out var index) || !TryFindMember(index, member, out var slot))
        {
            return false;
        }

        if (!_parties[index].Members[slot].Offline)
        {
            Preserve();
            _parties[index].Members[slot].Offline = true;
            _parties[index].Members[slot].OfflineSinceTick = tick.Value;
        }

        return true;
    }

    /// <summary>Runs the deterministic maintenance of one tick: invite expiry and leader-offline dissolution.</summary>
    /// <param name="tick">The authoritative tick.</param>
    /// <returns>
    /// The number of maintenance transitions applied: expired invites plus dissolved parties.
    /// </returns>
    /// <remarks>
    /// Invites expire when <c>tick &gt;= expiryTick</c>. A party dissolves when its leader has been offline
    /// for at least <see cref="PartyRules.LeaderOfflineGraceTicks"/> ticks. Both rules compare ticks only;
    /// nothing reads the wall clock.
    /// </remarks>
    public int Advance(Tick tick)
    {
        var expired = ExpireInvites(tick);
        return expired + DissolveAbandonedLeaders(tick);
    }

    string ISavedState.Key => SavedKey;

    long ISavedState.Revision => Revision;

    void ITickUndo.Mark()
    {
        _marking = true;
        _preserved = false;
    }

    void ITickUndo.Undo()
    {
        _marking = false;
        if (!_preserved || _marked is not { } marked)
        {
            return;
        }

        _preserved = false;
        marked.Parties.CopyTo(_parties, 0);
        marked.Invites.CopyTo(_invites, 0);
        marked.Changes.AsSpan(0, marked.ChangeCount).CopyTo(_changes);
        PendingChangeCount = marked.ChangeCount;
        DroppedChangeCount = marked.DroppedChangeCount;
        _nextPartyId = marked.NextPartyId;

        // Forward, never back: a reader that saw the number of the undone state must look again.
        Revision++;
    }

    // Copies the state before the first write after a mark, so a tick that changes no party costs nothing.
    private void Preserve()
    {
        if (!_marking || _preserved)
        {
            return;
        }

        var marked = _marked ??= new Marked();
        _parties.CopyTo(marked.Parties, 0);
        _invites.CopyTo(marked.Invites, 0);
        _changes.AsSpan(0, PendingChangeCount).CopyTo(marked.Changes);
        marked.ChangeCount = PendingChangeCount;
        marked.DroppedChangeCount = DroppedChangeCount;
        marked.NextPartyId = _nextPartyId;
        _preserved = true;
    }

    /// <inheritdoc />
    public string Write()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteNumber("next", _nextPartyId);
            json.WriteStartArray("parties");
            for (var index = 0; index < PartyCapacity; index++)
            {
                var record = _parties[index];
                if (!record.Active)
                {
                    continue;
                }

                json.WriteStartObject();
                json.WriteNumber("id", record.Id.Value);
                json.WriteString("leader", record.Leader.Value);
                json.WriteStartArray("members");
                for (var slot = 0; slot < record.MemberCount; slot++)
                {
                    json.WriteStringValue(record.Members[slot].Key.Value);
                }

                json.WriteEndArray();
                json.WriteStartArray("names");
                for (var slot = 0; slot < record.MemberCount; slot++)
                {
                    json.WriteStringValue(record.Members[slot].Name.ToString());
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Every member starts offline at tick zero: nobody is connected after a restart, and a party whose leader
    /// stays away past <see cref="PartyRules.LeaderOfflineGraceTicks"/> dissolves as after a disconnect.
    /// </remarks>
    public bool TryRead(string data)
    {
        ArgumentNullException.ThrowIfNull(data);

        ulong next;
        var read = new List<(ulong Id, EntityKey Leader, EntityKey[] Members, string[] Names)>();
        try
        {
            using var document = JsonDocument.Parse(data);
            next = document.RootElement.GetProperty("next").GetUInt64();
            foreach (var party in document.RootElement.GetProperty("parties").EnumerateArray())
            {
                read.Add(
                    (
                        party.GetProperty("id").GetUInt64(),
                        new EntityKey(party.GetProperty("leader").GetGuid()),
                        [
                            .. party
                                .GetProperty("members")
                                .EnumerateArray()
                                .Select(member => new EntityKey(member.GetGuid())),
                        ],
                        party.TryGetProperty("names", out var names)
                            ? [.. names.EnumerateArray().Select(static name => name.GetString() ?? string.Empty)]
                            : []
                    )
                );
            }
        }
        catch (Exception exception)
            when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return false;
        }

        Clear();
        var whole = true;
        foreach (var (id, leader, members, names) in read)
        {
            if (!Restore(new PartyId(id), leader, members))
            {
                whole = false;
                continue;
            }

            for (var index = 0; index < members.Length; index++)
            {
                _ = SetOffline(members[index], Tick.Zero);
                if (index < names.Length && names[index].Length > 0)
                {
                    Remember(members[index], FixedString64.From(names[index]));
                }
            }
        }

        _nextPartyId = Math.Max(_nextPartyId, next);
        return whole;
    }

    /// <summary>Removes every membership, invite, fact, and pending state from the registry.</summary>
    /// <remarks>
    /// <para>
    /// A server restart rebuilds the registry from the durable roster; the ephemeral state of a previous
    /// process must never leak into a new one.
    /// </para>
    /// <para>
    /// <see cref="Revision"/> is monotonic and never reset: clearing is itself a change, so a host that
    /// cached the previous revision sees a different value and rebuilds its party key sets.
    /// </para>
    /// </remarks>
    public void Clear()
    {
        Array.Clear(_parties);
        Array.Clear(_invites);
        PendingChangeCount = 0;
        DroppedChangeCount = 0;
        Revision++;
    }

    /// <summary>Puts one saved party back, recording no change fact.</summary>
    /// <param name="party">The party identity. Must be non-empty and not already active.</param>
    /// <param name="leader">The durable identity of the leader.</param>
    /// <param name="members">
    /// The members in order. The leader may also appear; empty, duplicate, and leader entries are ignored.
    /// </param>
    /// <returns><see langword="true"/> when the party was restored.</returns>
    public bool Restore(PartyId party, EntityKey leader, ReadOnlySpan<EntityKey> members)
    {
        if (party.IsEmpty || leader.IsEmpty || members.Length > MaxMembers)
        {
            return false;
        }

        if (TryFindPartyOf(leader, out _))
        {
            return false;
        }

        for (var index = 0; index < PartyCapacity; index++)
        {
            if (_parties[index].Active && _parties[index].Id.Equals(party))
            {
                return false;
            }
        }

        Span<EntityKey> roster = stackalloc EntityKey[MaxMembers];
        var count = 0;
        roster[count++] = leader;

        for (var index = 0; index < members.Length; index++)
        {
            var member = members[index];
            if (member.IsEmpty || member.Equals(leader) || Contains(roster, count, member))
            {
                continue;
            }

            if (TryFindPartyOf(member, out _))
            {
                return false;
            }

            if (count == MaxMembers)
            {
                return false;
            }

            roster[count++] = member;
        }

        if (count > Rules.SizeLimit)
        {
            return false;
        }

        var slot = -1;
        for (var index = 0; index < PartyCapacity; index++)
        {
            if (!_parties[index].Active)
            {
                slot = index;
                break;
            }
        }

        if (slot < 0)
        {
            return false;
        }

        var record = new PartyRecord
        {
            Id = party,
            Leader = leader,
            MemberCount = count,
            Active = true,
        };

        for (var index = 0; index < count; index++)
        {
            record.Members[index] = new MemberState { Key = roster[index] };
        }

        _parties[slot] = record;

        if (party.Value >= _nextPartyId)
        {
            _nextPartyId = party.Value == ulong.MaxValue ? ulong.MaxValue : party.Value + 1;
        }

        Revision++;
        return true;
    }

    /// <summary>Determines whether an identity already appears in a roster prefix.</summary>
    private static bool Contains(ReadOnlySpan<EntityKey> roster, int count, EntityKey member)
    {
        for (var index = 0; index < count; index++)
        {
            if (roster[index].Equals(member))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Clears the drained change facts.</summary>
    public void ClearPendingChanges() => PendingChangeCount = 0;

    /// <summary>Gets the change facts to a caller-owned buffer, keeping the ones that did not fit.</summary>
    /// <param name="destination">The buffer to fill.</param>
    /// <returns>The number of facts copied.</returns>
    /// <remarks>
    /// <para>
    /// Use this from the coordinator after the global phase; it never allocates. A destination that is too
    /// small copies its prefix and shifts the remainder to the front, so no fact is lost. The next drain
    /// returns the rest; <see cref="PendingChangeCount"/> reports how many are still pending.
    /// </para>
    /// </remarks>
    public int DrainPendingChanges(Span<PartyChangeFact> destination)
    {
        var count = Math.Min(PendingChangeCount, destination.Length);

        for (var index = 0; index < count; index++)
        {
            destination[index] = _changes[index];
        }

        PendingChangeCount -= count;

        for (var index = 0; index < PendingChangeCount; index++)
        {
            _changes[index] = _changes[index + count];
        }

        return count;
    }

    /// <summary>Builds the immutable roster view of one party slot.</summary>
    private PartyView BuildView(int index)
    {
        var record = _parties[index];
        Span<EntityKey> members = stackalloc EntityKey[MaxMembers];

        for (var slot = 0; slot < record.MemberCount; slot++)
        {
            members[slot] = record.Members[slot].Key;
        }

        return new PartyView(record.Id, record.Leader, members[..record.MemberCount]);
    }

    /// <summary>Finds the active party a durable member belongs to.</summary>
    private bool TryFindPartyOf(EntityKey member, out int index)
    {
        for (var candidate = 0; candidate < PartyCapacity; candidate++)
        {
            if (!_parties[candidate].Active)
            {
                continue;
            }

            if (_parties[candidate].Contains(member))
            {
                index = candidate;
                return true;
            }
        }

        index = -1;
        return false;
    }

    /// <summary>Finds a member position inside one party slot.</summary>
    private bool TryFindMember(int index, EntityKey member, out int slot)
    {
        var record = _parties[index];

        for (var candidate = 0; candidate < record.MemberCount; candidate++)
        {
            if (record.Members[candidate].Key.Equals(member))
            {
                slot = candidate;
                return true;
            }
        }

        slot = -1;
        return false;
    }

    /// <summary>Finds the outstanding invite from one actor to one target.</summary>
    private bool TryFindInvite(EntityKey actor, EntityKey target, out int index)
    {
        for (var candidate = 0; candidate < InviteCapacity; candidate++)
        {
            var invite = _invites[candidate];

            if (invite.Active && invite.Actor.Equals(actor) && invite.Target.Equals(target))
            {
                index = candidate;
                return true;
            }
        }

        index = -1;
        return false;
    }

    /// <summary>Finds any outstanding invite for a target, regardless of the inviting leader.</summary>
    private bool TryFindInvite(EntityKey target, out int index)
    {
        for (var candidate = 0; candidate < InviteCapacity; candidate++)
        {
            if (_invites[candidate].Active && _invites[candidate].Target.Equals(target))
            {
                index = candidate;
                return true;
            }
        }

        index = -1;
        return false;
    }

    /// <summary>Reserves a free invite slot.</summary>
    private bool TryReserveInvite(out int index)
    {
        for (var candidate = 0; candidate < InviteCapacity; candidate++)
        {
            if (!_invites[candidate].Active)
            {
                index = candidate;
                return true;
            }
        }

        index = -1;
        return false;
    }

    /// <summary>Reserves a free party slot and allocates its deterministic identity.</summary>
    private int ReserveParty(out PartyId party)
    {
        for (var candidate = 0; candidate < PartyCapacity; candidate++)
        {
            if (_parties[candidate].Active)
            {
                continue;
            }

            _parties[candidate] = default;
            _parties[candidate].Id = new PartyId(_nextPartyId);
            _parties[candidate].Active = true;
            _nextPartyId++;
            party = _parties[candidate].Id;
            return candidate;
        }

        party = PartyId.Empty;
        return -1;
    }

    /// <summary>Removes one member and applies leadership transfer or dissolution.</summary>
    private void RemoveMember(int index, EntityKey member, Tick tick, PartyChangeKind kind)
    {
        var record = _parties[index];

        if (!TryFindMember(index, member, out var slot))
        {
            return;
        }

        var wasLeader = record.Leader.Equals(member);
        Preserve();

        for (var position = slot; position < record.MemberCount - 1; position++)
        {
            record.Members[position] = record.Members[position + 1];
        }

        record.Members[record.MemberCount - 1] = default;
        record.MemberCount--;
        _parties[index] = record;

        Record(new PartyChangeFact(member, record.Id, record.Leader, kind, tick));

        if (record.MemberCount == 0)
        {
            Deactivate(index);
            return;
        }

        if (record.MemberCount < 2)
        {
            Dissolve(index, tick);
            return;
        }

        if (!wasLeader)
        {
            return;
        }

        var newLeader = record.Members[0].Key;
        _parties[index].Leader = newLeader;
        Record(new PartyChangeFact(newLeader, record.Id, newLeader, PartyChangeKind.LeaderChanged, tick));
    }

    /// <summary>Dissolves a party, recording one disband fact and one removal write per member.</summary>
    private void Dissolve(int index, Tick tick)
    {
        var record = _parties[index];
        Preserve();

        for (var slot = 0; slot < record.MemberCount; slot++)
        {
            var member = record.Members[slot].Key;
            Record(new PartyChangeFact(member, record.Id, record.Leader, PartyChangeKind.Disbanded, tick));
        }

        Deactivate(index);
    }

    /// <summary>Clears one party slot and releases its storage.</summary>
    private void Deactivate(int index) => _parties[index] = default;

    /// <summary>Removes the invites whose deadline has arrived.</summary>
    private int ExpireInvites(Tick tick)
    {
        var expired = 0;

        for (var index = 0; index < InviteCapacity; index++)
        {
            var invite = _invites[index];

            if (invite.Active && tick.Value >= invite.ExpiryTick)
            {
                Preserve();
                _invites[index] = default;
                expired++;
            }
        }

        return expired;
    }

    /// <summary>Dissolves the parties whose leader has been offline beyond the grace period.</summary>
    private int DissolveAbandonedLeaders(Tick tick)
    {
        var dissolved = 0;

        for (var index = 0; index < PartyCapacity; index++)
        {
            if (!_parties[index].Active || !TryFindMember(index, _parties[index].Leader, out var slot))
            {
                continue;
            }

            var leader = _parties[index].Members[slot];
            if (!leader.Offline)
            {
                continue;
            }

            if (tick.Value - leader.OfflineSinceTick < Rules.LeaderOfflineGraceTicks)
            {
                continue;
            }

            Dissolve(index, tick);
            dissolved++;
        }

        return dissolved;
    }

    /// <summary>Records one change fact, dropping the oldest and counting it when the ring is full.</summary>
    private void Record(in PartyChangeFact change)
    {
        if (PendingChangeCount == ChangeCapacity)
        {
            for (var index = 1; index < ChangeCapacity; index++)
            {
                _changes[index - 1] = _changes[index];
            }

            PendingChangeCount--;
            DroppedChangeCount++;
        }

        _changes[PendingChangeCount] = change;
        PendingChangeCount++;
        Revision++;
    }

    /// <summary>Computes an invite deadline from a tick and a positive tick lifetime.</summary>
    private static long ExpiryTick(Tick tick, int ticks) =>
        tick.Value > long.MaxValue - ticks ? long.MaxValue : tick.Value + ticks;

    private sealed class Marked
    {
        public PartyRecord[] Parties { get; } = new PartyRecord[PartyCapacity];

        public InviteRecord[] Invites { get; } = new InviteRecord[InviteCapacity];

        public PartyChangeFact[] Changes { get; } = new PartyChangeFact[ChangeCapacity];

        public int ChangeCount { get; set; }

        public int DroppedChangeCount { get; set; }

        public ulong NextPartyId { get; set; }
    }

    /// <summary>One party slot: roster, leader, and activation state.</summary>
    private struct PartyRecord
    {
        public PartyId Id;
        public EntityKey Leader;
        public PartyMemberStateBuffer Members;
        public int MemberCount;
        public bool Active;

        /// <summary>Determines whether a member identity is on this roster.</summary>
        public readonly bool Contains(EntityKey member)
        {
            for (var slot = 0; slot < MemberCount; slot++)
            {
                if (Members[slot].Key.Equals(member))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>One member position: durable identity plus the offline grace timer.</summary>
    private struct MemberState
    {
        public EntityKey Key;
        public FixedString64 Name;
        public long OfflineSinceTick;
        public bool Offline;
    }

    /// <summary>The inline member storage behind <see cref="PartyRecord"/>.</summary>
    [System.Runtime.CompilerServices.InlineArray(MaxMembers)]
    private struct PartyMemberStateBuffer
    {
        private MemberState _element0;
    }

    /// <summary>One outstanding invitation.</summary>
    private struct InviteRecord
    {
        public EntityKey Actor;
        public EntityKey Target;
        public long ExpiryTick;
        public bool Active;
    }
}
