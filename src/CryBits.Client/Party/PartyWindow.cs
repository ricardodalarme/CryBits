using CryBits.Client.Screens;
using CryBits.Client.Statuses;
using CryBits.Gameplay.Shared.Party;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using System.Globalization;

namespace CryBits.Client.Party;

/// <summary>The party window: members, nearby players, invites and leaving.</summary>
public sealed class PartyWindow(ScreenContext context) : ClientWindow(context)
{
    private readonly PlayerNames _names = PlayerNames.Of(context);

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Party;

    /// <inheritdoc />
    public override bool ShowsNearbyPlayers => true;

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
        if (player.IsEmpty || player == Context.Player.Key || !_names.IsNearby(player))
        {
            return false;
        }

        _partyTarget = player;
        _names.Remember(player);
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

        if (target.IsEmpty || target == Context.Player.Key || !_names.IsNearby(target))
        {
            SetPartyMessage(Context.Texts.Local("ui.party.no_target", "Choose a nearby player first."));
            return false;
        }

        _partyTarget = target;
        _names.Remember(target);
        _partyPendingTarget = target;
        _partyPendingInvite = target;
        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Format("ui.party.inviting", "Inviting {0}...", _names.Name(target));
        _ = Context.Requests.Run(() => CompletePartyCommandAsync(
            PartyPending.Invite,
            target,
            () => Context.Session.Commands.PartyInviteAsync(target)));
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

        if (leader.IsEmpty || leader == Context.Player.Key || !_names.IsNearby(leader))
        {
            SetPartyMessage(Context.Texts.Local("ui.party.no_leader", "Choose the inviting player in Nearby first."));
            return false;
        }

        _partyTarget = leader;
        _names.Remember(leader);
        _partyPendingTarget = leader;
        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Format("ui.party.accepting", "Accepting {0}'s invite...", _names.Name(leader));
        _ = Context.Requests.Run(() => CompletePartyCommandAsync(
            PartyPending.Accept,
            leader,
            () => Context.Session.Commands.PartyAcceptAsync(leader)));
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

            SetPartyMessage(Context.Texts.Local("ui.party.not_in_party", "You are not in a party."));
            return false;
        }

        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Local("ui.party.leaving", "Leaving the party...");
        _ = Context.Requests.Run(() => CompletePartyCommandAsync(
            PartyPending.Leave,
            EntityKey.Empty,
            () => Context.Session.Commands.PartyLeaveAsync()));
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
        _names.Remember(leader);
        _partyWaiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Format("ui.party.declining", "Declining {0}'s invitation...", _names.Name(leader));
        _ = Context.Requests.Run(() => CompletePartyCommandAsync(
            PartyPending.Decline,
            leader,
            () => Context.Session.Commands.PartyLeaveAsync()));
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
            SetPartyMessage(Context.Texts.Friendly(result.Error!));
            Context.Log.Add(_partyMessage);
            return;
        }

        _partyWaiting = false;
        switch (pending)
        {
            case PartyPending.Invite:
                _partyMessage = Context.Texts.Format(
                    "ui.party.invite_sent",
                    "Invite sent to {0}. Waiting for an answer.",
                    _names.Name(target));
                break;

            case PartyPending.Accept:
                _partyOptimisticAccept = true;
                _partyBeforeOptimistic = [.. _partyMembers];
                _partyLeaderBeforeOptimistic = _partyLeader;
                _partyInvited = false;
                AddPartyMember(target);
                _partyLeader = target;
                AddPartyMember(Context.Player.Key);
                _partyMessage = Context.Texts.Format("ui.party.joined", "You joined {0}'s party.", _names.Name(target));
                break;

            case PartyPending.Leave:
                ClearPartyRoster();
                _partyMessage = Context.Texts.Local("ui.party.left", "You left the party.");
                break;

            case PartyPending.Decline:
                _partyInvited = false;
                _partyInviteLeader = EntityKey.Empty;
                _partyPendingTarget = EntityKey.Empty;
                _partyMessage = Context.Texts.Local("ui.party.declined", "Invitation declined.");
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised.Kind == ClientEventKind.Party)
        {
            RecordParty(raised);
        }
        else if (raised.Kind == ClientEventKind.PartyRoster)
        {
            RecordPartyRoster(raised);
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
            _names.Learn(member.Key, member.Name);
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
        EntityKey changed = raised.Subject;
        var kind = (PartyChangeKind)raised.Detail;
        bool self = !Context.Player.Key.IsEmpty && changed == Context.Player.Key;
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
                    _names.Remember(_partyInviteLeader);
                }

                SetPartyMessage(_partyInviteLeader.IsEmpty
                    ? Context.Texts.Local(
                        "ui.party.invited",
                        "A party invite arrived. Choose the leader in Nearby and press Accept.")
                    : Context.Texts.Format(
                        "ui.party.invited_by",
                        "{0} invited you to a party. Press Accept or Leave to decline.",
                        _names.Name(_partyInviteLeader)));
                break;

            case PartyChangeKind.Joined when self:
                {
                    _partyWaiting = false;
                    _partyInvited = false;
                    bool outgoingInvite = !_partyPendingInvite.IsEmpty;
                    EntityKey partner = _partyPendingTarget;
                    EntityKey leader = !raised.Target.IsEmpty ? raised.Target : _partyInviteLeader;
                    _partyInviteLeader = EntityKey.Empty;
                    AddPartyMember(Context.Player.Key);
                    if (!leader.IsEmpty && leader != Context.Player.Key)
                    {
                        AddPartyMember(leader);
                    }
                    else if (!partner.IsEmpty && partner != Context.Player.Key)
                    {
                        AddPartyMember(partner);
                    }

                    if (!leader.IsEmpty)
                    {
                        _partyLeader = leader;
                    }
                    else if (_partyLeader.IsEmpty)
                    {
                        _partyLeader = outgoingInvite || partner.IsEmpty ? Context.Player.Key : partner;
                    }

                    _partyPendingTarget = EntityKey.Empty;
                    _partyPendingInvite = EntityKey.Empty;
                    _partyMessage = Context.Texts.Local("ui.party.joined_self", "Party joined.");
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
                    ? Context.Texts.Local("ui.party.disbanded", "The party disbanded.")
                    : Context.Texts.Local("ui.party.left", "You left the party.");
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
                        ? Context.Texts.Local("ui.party.you_lead", "You are now the party leader.")
                        : Context.Texts.Format("ui.party.leader_changed", "{0} is now the party leader.", _names.Name(_partyLeader));
                }

                break;

            case PartyChangeKind.Disbanded:
                ClearPartyRoster();
                _partyMessage = Context.Texts.Local("ui.party.disbanded", "The party disbanded.");
                break;

            case PartyChangeKind.Declined when self:
                _partyInvited = false;
                _partyInviteLeader = EntityKey.Empty;
                _partyWaiting = false;
                _partyMessage = Context.Texts.Local("ui.party.declined", "Invitation declined.");
                break;

            case PartyChangeKind.Declined:
                _partyMessage = Context.Texts.Format(
                    "ui.party.invite_declined_by",
                    "{0} declined your party invitation.",
                    _names.Name(changed));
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

    /// <inheritdoc />
    public override bool OnRefused(string message)
    {
        if (!_partyWaiting && !_partyOptimisticAccept && _partyPendingInvite.IsEmpty)
        {
            return false;
        }

        CompletePartyRefusal(message);
        return true;
    }

    /// <inheritdoc />
    public override void Update()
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
            _partyMessage = Context.Texts.Local("ui.party.timeout", "The server did not answer.");
        }
    }

    private void AddPartyMember(EntityKey key)
    {
        if (key.IsEmpty || _partyMembers.Contains(key))
        {
            return;
        }

        _partyMembers.Add(key);
        _names.Remember(key);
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
            return Context.Texts.Local("ui.party.waiting", "Waiting for the server...");
        }

        if (_partyMessage.Length > 0)
        {
            return _partyMessage;
        }

        if (_partyInvited)
        {
            return Context.Texts.Local(
                "ui.party.invited",
                "A party invite arrived. Choose the leader in Nearby and press Accept.");
        }

        return InParty
            ? Context.Texts.Local("ui.party.hint", "Choose a nearby player to invite, or press Leave.")
            : Context.Texts.Local("ui.party.hint_none", "Choose a nearby player and press Invite.");
    }

    private IReadOnlyList<ListEntry> PartyMemberRows()
    {
        if (_partyMembers.Count == 0)
        {
            return [new ListEntry(Context.Texts.Local("ui.party.none", "No party yet."), () => { })];
        }

        var rows = new List<ListEntry>(_partyMembers.Count);
        foreach (EntityKey member in _partyMembers)
        {
            EntityKey key = member;
            string role = member == _partyLeader
                ? Context.Texts.Local("ui.party.leader", "leader")
                : Context.Texts.Local("ui.party.member", "member");
            string suffix = member == Context.Player.Key
                ? Context.Texts.Local("ui.party.you", " (you)")
                : string.Empty;
            string health;
            if (_partyRoster.TryGetValue(member, out ClientPartyMember rosterMember)
                && (rosterMember.MaxHp > 0 || rosterMember.Hp > 0))
            {
                health = string.Create(
                    CultureInfo.InvariantCulture,
                    $"HP {rosterMember.Hp}/{rosterMember.MaxHp}");
            }
            else if (Context.World.TryGet(member, out ReplicaEntity? entity))
            {
                _names.Remember(member);
                health = string.Create(
                    CultureInfo.InvariantCulture,
                    $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}");
            }
            else
            {
                health = Context.Texts.Local("ui.party.health_unknown", "HP --");
            }

            string statuses = StatusText.Summary(Context, member);
            rows.Add(new ListEntry(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{role}: {_names.Name(member)}{suffix}  {health}{statuses}"),
                () =>
                {
                    if (key != Context.Player.Key)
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
        foreach (EntityKey key in _names.Nearby())
        {
            EntityKey at = key;
            _names.Remember(key);
            string marker = key == _partyTarget ? "> " : "  ";
            string health = Context.World.TryGet(key, out ReplicaEntity? entity)
                ? string.Create(CultureInfo.InvariantCulture, $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}")
                : Context.Texts.Local("ui.party.health_unknown", "HP --");
            rows.Add(new ListEntry(
                string.Create(CultureInfo.InvariantCulture, $"{marker}{_names.Name(key)}  {health}"),
                () => _partyTarget = at));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.party.no_nearby", "No other players nearby."), () => { }));
        }

        return rows;
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Values["hud.party_button"] = () => Context.Texts.Local("ui.hud.party_button", "Party (P)");
        b.Flags["window.party"] = () => IsOpen;
        b.Flags["party.waiting"] = () => _partyWaiting;
        b.Values["party.title"] = () => Context.Texts.Local("ui.party.title", "Party");
        b.Values["party.status"] = PartyStatus;
        b.Values["party.members_title"] = () => Context.Texts.Local("ui.party.members_title", "Members");
        b.Values["party.nearby_title"] = () => Context.Texts.Local("ui.party.nearby_title", "Nearby players");
        b.Lists[PartyMembersList] = PartyMemberRows;
        b.Lists[PartyNearbyList] = PartyNearbyRows;
        b.Actions["rpg.toggle_party"] = () => IsOpen = !IsOpen;
        b.Actions["rpg.close_party"] = () => IsOpen = false;
        b.Actions["rpg.party_invite"] = () =>
        {
            if (_partyWaiting)
            {
                return;
            }

            if (_partyTarget.IsEmpty)
            {
                SetPartyMessage(Context.Texts.Local("ui.party.no_target", "Choose a nearby player first."));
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
                SetPartyMessage(Context.Texts.Local("ui.party.no_leader", "Choose the inviting player in Nearby first."));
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
