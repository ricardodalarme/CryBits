using CryBits.Client.Screens.Shared;
using CryBits.Contracts.Events;
using System.Globalization;
using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Client.Session;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>The party window: members, nearby players, invites and leaving.</summary>
public sealed partial class ClientScreens
{
    private bool _partyOpen;
    /// <summary>The list name of the party roster in the default interface.</summary>
    public const string PartyMembersList = "party.members";

    /// <summary>The list name of nearby players the player can invite or accept.</summary>
    public const string PartyNearbyList = "party.nearby";

    private enum PartyPending : byte
    {
        None,
        Invite,
        Accept,
        Leave,
        Decline,
    }

    private readonly List<EntityKey> _partyMembers = [];
    private readonly Dictionary<EntityKey, string> _knownNames = [];
    private readonly Dictionary<EntityKey, ClientPartyMember> _partyRoster = [];
    private EntityKey _partyInviteLeader;
    private EntityKey _partyLeader;
    private EntityKey _partyTarget;
    private EntityKey _partyPendingTarget;
    private EntityKey _partyPendingInvite;
    private bool _partyWaiting;
    private bool _partyInvited;
    private bool _partyOptimisticAccept;
    private long _partySince;
    private string _partyMessage = string.Empty;
    private List<EntityKey>? _partyBeforeOptimistic;
    private EntityKey _partyLeaderBeforeOptimistic;

    /// <summary>Whether the party window is open.</summary>
    public bool PartyOpen
    {
        get => _partyOpen;
        set
        {
            if (_partyOpen != value)
            {
                _partyOpen = value;
                Bindings.Changed();
            }
        }
    }

    /// <summary>Whether a party request is waiting for the server or the other player.</summary>
    public bool PartyWaiting => _partyWaiting;

    /// <summary>The party leader's durable identity, or <see cref="EntityKey.Empty"/> when not in a party.</summary>
    public EntityKey PartyLeader => _partyLeader;

    /// <summary>The nearby player selected for invite or accept, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey SelectedPartyPlayer => _partyTarget;

    /// <summary>The local player's party roster in join order.</summary>
    public IReadOnlyList<EntityKey> PartyMembers => [.. _partyMembers];

    /// <summary>Returns whether the local player's party has at least two members.</summary>
    public bool InParty => !_partyLeader.IsEmpty || _partyMembers.Count > 0;

    /// <summary>Selects one nearby player as the invite or accept target.</summary>
    /// <param name="player">The nearby player's durable identity.</param>
    /// <returns><see langword="true"/> when the player is another player currently in the replica.</returns>
    public bool SelectPartyPlayer(EntityKey player)
    {
        if (player.IsEmpty || player == _player.Key || !IsNearbyPlayer(player))
        {
            return false;
        }

        _partyTarget = player;
        RememberName(player);
        _partyMessage = string.Empty;
        return true;
    }

    /// <summary>Invites a nearby player into the local player's party.</summary>
    /// <param name="target">The nearby player to invite.</param>
    /// <returns><see langword="true"/> when the invite request was started.</returns>
    public bool InviteToParty(EntityKey target)
    {
        if (_partyWaiting)
        {
            return false;
        }

        if (target.IsEmpty || target == _player.Key || !IsNearbyPlayer(target))
        {
            SetPartyMessage(Local("ui.party.no_target", "Choose a nearby player first."));
            return false;
        }

        _partyTarget = target;
        RememberName(target);
        _partyPendingTarget = target;
        _partyPendingInvite = target;
        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Format("ui.party.inviting", "Inviting {0}...", NameOfKey(target));
        _ = OnGameThread(() => CompletePartyCommandAsync(
            PartyPending.Invite,
            target,
            () => _session.PartyInviteAsync(target)));
        return true;
    }

    /// <summary>Accepts an invitation from a selected nearby leader.</summary>
    /// <param name="leader">The player that invited the local player.</param>
    /// <returns><see langword="true"/> when the accept request was started.</returns>
    public bool AcceptPartyInvite(EntityKey leader)
    {
        if (_partyWaiting)
        {
            return false;
        }

        if (leader.IsEmpty || leader == _player.Key || !IsNearbyPlayer(leader))
        {
            SetPartyMessage(Local("ui.party.no_leader", "Choose the inviting player in Nearby first."));
            return false;
        }

        _partyTarget = leader;
        RememberName(leader);
        _partyPendingTarget = leader;
        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Format("ui.party.accepting", "Accepting {0}'s invite...", NameOfKey(leader));
        _ = OnGameThread(() => CompletePartyCommandAsync(
            PartyPending.Accept,
            leader,
            () => _session.PartyAcceptAsync(leader)));
        return true;
    }

    /// <summary>Leaves the local player's party, or declines an outstanding invitation.</summary>
    /// <returns><see langword="true"/> when the leave or decline request was started.</returns>
    public bool LeaveParty()
    {
        if (_partyWaiting)
        {
            return false;
        }

        if (!InParty)
        {
            if (_partyInvited && !_partyInviteLeader.IsEmpty)
            {
                return DeclinePartyInvite(_partyInviteLeader);
            }

            SetPartyMessage(Local("ui.party.not_in_party", "You are not in a party."));
            return false;
        }

        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Local("ui.party.leaving", "Leaving the party...");
        _ = OnGameThread(() => CompletePartyCommandAsync(
            PartyPending.Leave,
            EntityKey.Empty,
            () => _session.PartyLeaveAsync()));
        return true;
    }

    /// <summary>Declines an invitation from a leader.</summary>
    /// <param name="leader">The player that invited the local player.</param>
    /// <returns><see langword="true"/> when the decline request was started.</returns>
    public bool DeclinePartyInvite(EntityKey leader)
    {
        if (_partyWaiting || _partyInviteLeader.IsEmpty || leader.IsEmpty || leader != _partyInviteLeader)
        {
            return false;
        }

        _partyPendingTarget = leader;
        _partyTarget = leader;
        RememberName(leader);
        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Format("ui.party.declining", "Declining {0}'s invitation...", NameOfKey(leader));
        _ = OnGameThread(() => CompletePartyCommandAsync(
            PartyPending.Decline,
            leader,
            () => _session.PartyLeaveAsync()));
        return true;
    }

    private async Task CompletePartyCommandAsync(
        PartyPending pending,
        EntityKey target,
        Func<Task<ClientCommandResult>> request)
    {
        ClientCommandResult result;
        try
        {
            result = await request();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            _partyWaiting = false;
                _partyPendingTarget = EntityKey.Empty;
            _partyPendingInvite = EntityKey.Empty;
            SetPartyMessage(Friendly(result.Error!));
            Log(_partyMessage);
            return;
        }

        _partyWaiting = false;
        switch (pending)
        {
            case PartyPending.Invite:
                _partyMessage = Format(
                    "ui.party.invite_sent",
                    "Invite sent to {0}. Waiting for an answer.",
                    NameOfKey(target));
                break;

            case PartyPending.Accept:
                _partyOptimisticAccept = true;
                _partyBeforeOptimistic = [.. _partyMembers];
                _partyLeaderBeforeOptimistic = _partyLeader;
                _partyInvited = false;
                AddPartyMember(target);
                _partyLeader = target;
                AddPartyMember(_player.Key);
                _partyMessage = Format("ui.party.joined", "You joined {0}'s party.", NameOfKey(target));
                break;

            case PartyPending.Leave:
                ClearPartyRoster();
                _partyMessage = Local("ui.party.left", "You left the party.");
                break;

            case PartyPending.Decline:
                _partyInvited = false;
                _partyInviteLeader = EntityKey.Empty;
                _partyPendingTarget = EntityKey.Empty;
                _partyMessage = Local("ui.party.declined", "Invitation declined.");
                break;
        }
    }

    private void RecordPartyRoster(in ClientEvent raised)
    {
        _partyMembers.Clear();
        _partyRoster.Clear();
        _partyLeader = raised.Subject;

        foreach (ClientPartyMember member in raised.PartyMembers)
        {
            if (member.Key.IsEmpty)
            {
                continue;
            }

            AddPartyMember(member.Key);
            _partyRoster[member.Key] = member;
            if (!string.IsNullOrEmpty(member.Name))
            {
                _knownNames[member.Key] = member.Name;
            }
        }

        _partyOptimisticAccept = false;
        _partyBeforeOptimistic = null;
        _partyPendingTarget = EntityKey.Empty;
        _partyPendingInvite = EntityKey.Empty;
        _partyInvited = false;
        _partyInviteLeader = EntityKey.Empty;
        _partyWaiting = false;
    }

    private void RecordParty(in ClientEvent raised)
    {
        if (raised.Kind != ClientEventKind.Party)
        {
            return;
        }

        EntityKey changed = raised.Subject;
        var kind = (PartyChangeKind)raised.Detail;
        bool self = !_player.Key.IsEmpty && changed == _player.Key;
        if (self)
        {
            _partyOptimisticAccept = false;
            _partyBeforeOptimistic = null;
        }

        switch (kind)
        {
            case PartyChangeKind.Invited when self:
                _partyInvited = true;
                _partyWaiting = false;
                _partyInviteLeader = raised.Target;
                if (!_partyInviteLeader.IsEmpty)
                {
                    _partyTarget = _partyInviteLeader;
                    RememberName(_partyInviteLeader);
                }

                SetPartyMessage(_partyInviteLeader.IsEmpty
                    ? Local(
                        "ui.party.invited",
                        "A party invite arrived. Choose the leader in Nearby and press Accept.")
                    : Format(
                        "ui.party.invited_by",
                        "{0} invited you to a party. Press Accept or Leave to decline.",
                        NameOfKey(_partyInviteLeader)));
                break;

            case PartyChangeKind.Joined when self:
            {
                _partyWaiting = false;
                _partyInvited = false;
                bool outgoingInvite = !_partyPendingInvite.IsEmpty;
                EntityKey partner = _partyPendingTarget;
                EntityKey leader = !raised.Target.IsEmpty ? raised.Target : _partyInviteLeader;
                _partyInviteLeader = EntityKey.Empty;
                AddPartyMember(_player.Key);
                if (!leader.IsEmpty && leader != _player.Key)
                {
                    AddPartyMember(leader);
                }
                else if (!partner.IsEmpty && partner != _player.Key)
                {
                    AddPartyMember(partner);
                }

                if (!leader.IsEmpty)
                {
                    _partyLeader = leader;
                }
                else if (_partyLeader.IsEmpty)
                {
                    _partyLeader = outgoingInvite || partner.IsEmpty ? _player.Key : partner;
                }

                _partyPendingTarget = EntityKey.Empty;
                _partyPendingInvite = EntityKey.Empty;
                _partyMessage = Local("ui.party.joined_self", "Party joined.");
                break;
            }

            case PartyChangeKind.Joined:
                if (InParty || changed == _partyPendingInvite)
                {
                    AddPartyMember(changed);
                    if (!raised.Target.IsEmpty)
                    {
                        _partyLeader = raised.Target;
                        AddPartyMember(raised.Target);
                    }

                    if (_partyLeader.IsEmpty)
                    {
                        _partyLeader = changed;
                    }
                }

                break;

            case PartyChangeKind.Left when self:
            case PartyChangeKind.Kicked when self:
            case PartyChangeKind.Disbanded when self:
                ClearPartyRoster();
                _partyWaiting = false;
                _partyPendingTarget = EntityKey.Empty;
                _partyPendingInvite = EntityKey.Empty;
                _partyMessage = kind == PartyChangeKind.Disbanded
                    ? Local("ui.party.disbanded", "The party disbanded.")
                    : Local("ui.party.left", "You left the party.");
                break;

            case PartyChangeKind.Left:
            case PartyChangeKind.Kicked:
                _partyMembers.Remove(changed);
                if (_partyLeader == changed)
                {
                    _partyLeader = EntityKey.Empty;
                }

                break;

            case PartyChangeKind.LeaderChanged:
                if (self || _partyMembers.Contains(changed))
                {
                    _partyLeader = !raised.Target.IsEmpty ? raised.Target : changed;
                    _partyMessage = self
                        ? Local("ui.party.you_lead", "You are now the party leader.")
                        : Format("ui.party.leader_changed", "{0} is now the party leader.", NameOfKey(_partyLeader));
                }

                break;

            case PartyChangeKind.Disbanded:
                ClearPartyRoster();
                _partyMessage = Local("ui.party.disbanded", "The party disbanded.");
                break;

            case PartyChangeKind.Declined when self:
                _partyInvited = false;
                _partyInviteLeader = EntityKey.Empty;
                _partyWaiting = false;
                _partyMessage = Local("ui.party.declined", "Invitation declined.");
                break;

            case PartyChangeKind.Declined:
                _partyMessage = Format(
                    "ui.party.invite_declined_by",
                    "{0} declined your party invitation.",
                    NameOfKey(changed));
                break;
        }
    }

    private void CompletePartyRefusal(string message)
    {
        if (_partyOptimisticAccept)
        {
            _partyMembers.Clear();
            if (_partyBeforeOptimistic is not null)
            {
                _partyMembers.AddRange(_partyBeforeOptimistic);
            }

            _partyLeader = _partyLeaderBeforeOptimistic;
            _partyOptimisticAccept = false;
            _partyBeforeOptimistic = null;
        }

        _partyWaiting = false;
        _partyPendingTarget = EntityKey.Empty;
        _partyPendingInvite = EntityKey.Empty;
        _partyMessage = message;
    }

    private bool RefusePartyWaiting(string message)
    {
        if (!_partyWaiting && !_partyOptimisticAccept && _partyPendingInvite.IsEmpty)
        {
            return false;
        }

        CompletePartyRefusal(message);
        return true;
    }

    private void UpdatePartyWaiting()
    {
        if (!_partyWaiting)
        {
            return;
        }

        if (Environment.TickCount64 - _partySince > 5000)
        {
            _partyWaiting = false;
                _partyPendingTarget = EntityKey.Empty;
            _partyPendingInvite = EntityKey.Empty;
            _partyMessage = Local("ui.party.timeout", "The server did not answer.");
        }
    }

    private bool IsNearbyPlayer(EntityKey key) =>
        !key.IsEmpty && _world.TryGet(key, out ReplicaEntity? entity) && entity.Kind == EntityKind.Player;

    private string NameOfKey(EntityKey key)
    {
        if (key == _player.Key && _player.Name.Length > 0)
        {
            return _player.Name;
        }

        if (_partyRoster.TryGetValue(key, out ClientPartyMember rosterMember)
            && !string.IsNullOrEmpty(rosterMember.Name))
        {
            return rosterMember.Name;
        }

        if (_knownNames.TryGetValue(key, out string? known))
        {
            return known;
        }

        if (_world.TryGet(key, out ReplicaEntity? entity))
        {
            if (entity.Profile is { } profile && profile.Name.Length > 0)
            {
                _knownNames[key] = profile.Name;
                return profile.Name;
            }
        }

        return "Someone";
    }

    private void RememberName(EntityKey key)
    {
        string name = NameOfKey(key);
        if (name != "Someone" && !key.IsEmpty)
        {
            _knownNames[key] = name;
        }
    }

    private void AddPartyMember(EntityKey key)
    {
        if (key.IsEmpty || _partyMembers.Contains(key))
        {
            return;
        }

        _partyMembers.Add(key);
        RememberName(key);
    }

    private void ClearPartyRoster()
    {
        _partyMembers.Clear();
        _partyRoster.Clear();
        _partyLeader = EntityKey.Empty;
        _partyPendingInvite = EntityKey.Empty;
        _partyInviteLeader = EntityKey.Empty;
        _partyInvited = false;
        _partyOptimisticAccept = false;
        _partyBeforeOptimistic = null;
    }

    private void SetPartyMessage(string message) => _partyMessage = message;

    private string PartyStatus()
    {
        if (_partyWaiting)
        {
            return Local("ui.party.waiting", "Waiting for the server...");
        }

        if (_partyMessage.Length > 0)
        {
            return _partyMessage;
        }

        if (_partyInvited)
        {
            return Local(
                "ui.party.invited",
                "A party invite arrived. Choose the leader in Nearby and press Accept.");
        }

        return InParty
            ? Local("ui.party.hint", "Choose a nearby player to invite, or press Leave.")
            : Local("ui.party.hint_none", "Choose a nearby player and press Invite.");
    }

    private IReadOnlyList<ListEntry> PartyMemberRows()
    {
        if (_partyMembers.Count == 0)
        {
            return [new ListEntry(Local("ui.party.none", "No party yet."), () => { })];
        }

        var rows = new List<ListEntry>(_partyMembers.Count);
        foreach (EntityKey member in _partyMembers)
        {
            EntityKey key = member;
            string role = member == _partyLeader
                ? Local("ui.party.leader", "leader")
                : Local("ui.party.member", "member");
            string suffix = member == _player.Key
                ? Local("ui.party.you", " (you)")
                : string.Empty;
            string health;
            if (_partyRoster.TryGetValue(member, out ClientPartyMember rosterMember)
                && (rosterMember.MaxHp > 0 || rosterMember.Hp > 0))
            {
                health = string.Create(
                    CultureInfo.InvariantCulture,
                    $"HP {rosterMember.Hp}/{rosterMember.MaxHp}");
            }
            else if (_world.TryGet(member, out ReplicaEntity? entity))
            {
                RememberName(member);
                health = string.Create(
                    CultureInfo.InvariantCulture,
                    $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}");
            }
            else
            {
                health = Local("ui.party.health_unknown", "HP --");
            }

            string statuses = StatusText.Summary(_context, member);
            rows.Add(new ListEntry(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{role}: {NameOfKey(member)}{suffix}  {health}{statuses}"),
                () =>
                {
                    if (key != _player.Key)
                    {
                        SelectPartyPlayer(key);
                    }
                }));
        }

        return rows;
    }

    private IReadOnlyList<ListEntry> PartyNearbyRows()
    {
        var rows = new List<ListEntry>();
        var players = new List<EntityKey>();
        foreach (ReplicaEntity entity in _world.Entities)
        {
            if (entity.Kind == EntityKind.Player && entity.Key != _player.Key && !entity.Key.IsEmpty)
            {
                players.Add(entity.Key);
            }
        }

        players.Sort(static (left, right) => left.CompareTo(right));

        foreach (EntityKey key in players)
        {
            EntityKey at = key;
            RememberName(key);
            string marker = key == _partyTarget ? "> " : "  ";
            string health = _world.TryGet(key, out ReplicaEntity? entity)
                ? string.Create(CultureInfo.InvariantCulture, $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}")
                : Local("ui.party.health_unknown", "HP --");
            rows.Add(new ListEntry(
                string.Create(CultureInfo.InvariantCulture, $"{marker}{NameOfKey(key)}  {health}"),
                () => _partyTarget = at));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Local("ui.party.no_nearby", "No other players nearby."), () => { }));
        }

        return rows;
    }

    private void BindParty(InterfaceBindings b)
    {
        b.Flags["window.party"] = () => PartyOpen;
        b.Flags["party.waiting"] = () => _partyWaiting;
        b.Values["party.title"] = () => Local("ui.party.title", "Party");
        b.Values["party.status"] = PartyStatus;
        b.Values["party.members_title"] = () => Local("ui.party.members_title", "Members");
        b.Values["party.nearby_title"] = () => Local("ui.party.nearby_title", "Nearby players");
        b.Lists[PartyMembersList] = PartyMemberRows;
        b.Lists[PartyNearbyList] = PartyNearbyRows;
        b.Actions["rpg.toggle_party"] = () => PartyOpen = !PartyOpen;
        b.Actions["rpg.close_party"] = () => PartyOpen = false;
        b.Actions["rpg.party_invite"] = () =>
        {
            if (_partyWaiting)
            {
                return;
            }

            if (_partyTarget.IsEmpty)
            {
                SetPartyMessage(Local("ui.party.no_target", "Choose a nearby player first."));
                return;
            }

            InviteToParty(_partyTarget);
        };
        b.Actions["rpg.party_accept"] = () =>
        {
            if (_partyWaiting)
            {
                return;
            }

            if (_partyTarget.IsEmpty)
            {
                SetPartyMessage(Local("ui.party.no_leader", "Choose the inviting player in Nearby first."));
                return;
            }

            AcceptPartyInvite(_partyTarget);
        };
        b.Actions["rpg.party_leave"] = () =>
        {
            _ = LeaveParty();
        };
        b.Actions["rpg.party_decline"] = () =>
        {
            if (!_partyInviteLeader.IsEmpty)
            {
                _ = DeclinePartyInvite(_partyInviteLeader);
            }
        };
    }
}
