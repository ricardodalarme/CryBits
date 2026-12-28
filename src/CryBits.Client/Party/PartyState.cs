using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Client.Party;

/// <summary>The local player's party as the party window tells it: roster, invitations and requests in flight.</summary>
public sealed class PartyState(ScreenContext context, PlayerNames names) : ScreenPart(context)
{
    private readonly PlayerNames _names = names;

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
    private EntityKey _partyPendingTarget;
    private EntityKey _partyPendingInvite;
    private bool _partyInvited;
    private bool _partyOptimisticAccept;
    private long _partySince;
    private string _partyMessage = string.Empty;
    private List<EntityKey>? _partyBeforeOptimistic;
    private EntityKey _partyLeaderBeforeOptimistic;

    /// <summary>Whether a party request is waiting for the server or the other player.</summary>
    public bool Waiting { get; private set; }

    /// <summary>The party leader's durable identity, or <see cref="EntityKey.Empty"/> when not in a party.</summary>
    public EntityKey Leader { get; private set; }

    /// <summary>The nearby player selected for invite or accept, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey Selected { get; private set; }

    /// <summary>The local player's party roster in join order.</summary>
    public IReadOnlyList<EntityKey> Members => [.. _partyMembers];

    /// <summary>Returns whether the local player's party has at least two members.</summary>
    public bool InParty => !Leader.IsEmpty || _partyMembers.Count > 0;

    /// <summary>Selects one nearby player as the invite or accept target.</summary>
    /// <param name="player">The nearby player's durable identity.</param>
    /// <returns><see langword="true"/> when the player is another player currently in the replica.</returns>
    public bool Select(EntityKey player)
    {
        if (player.IsEmpty || player == Context.Player.Key || !_names.IsNearby(player))
        {
            return false;
        }

        Selected = player;
        _names.Remember(player);
        _partyMessage = string.Empty;
        return true;
    }

    /// <summary>Invites a nearby player into the local player's party.</summary>
    /// <param name="target">The nearby player to invite.</param>
    /// <returns><see langword="true"/> when the invite request was started.</returns>
    public bool Invite(EntityKey target)
    {
        if (Waiting)
        {
            return false;
        }

        if (target.IsEmpty || target == Context.Player.Key || !_names.IsNearby(target))
        {
            SetPartyMessage(Context.Texts.Local("ui.party.no_target", "Choose a nearby player first."));
            return false;
        }

        Selected = target;
        _names.Remember(target);
        _partyPendingTarget = target;
        _partyPendingInvite = target;
        Waiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Format("ui.party.inviting", "Inviting {0}...", _names.Name(target));
        _ = Context.Requests.Run(() =>
            CompletePartyCommandAsync(PartyPending.Invite, target, () =>
                Context.Session.Commands.PartyInviteAsync(target)
            )
        );
        return true;
    }

    /// <summary>Accepts an invitation from a selected nearby leader.</summary>
    /// <param name="leader">The player that invited the local player.</param>
    /// <returns><see langword="true"/> when the accept request was started.</returns>
    public bool Accept(EntityKey leader)
    {
        if (Waiting)
        {
            return false;
        }

        if (leader.IsEmpty || leader == Context.Player.Key || !_names.IsNearby(leader))
        {
            SetPartyMessage(Context.Texts.Local("ui.party.no_leader", "Choose the inviting player in Nearby first."));
            return false;
        }

        Selected = leader;
        _names.Remember(leader);
        _partyPendingTarget = leader;
        Waiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Format("ui.party.accepting", "Accepting {0}'s invite...", _names.Name(leader));
        _ = Context.Requests.Run(() =>
            CompletePartyCommandAsync(PartyPending.Accept, leader, () =>
                Context.Session.Commands.PartyAcceptAsync(leader)
            )
        );
        return true;
    }

    /// <summary>Leaves the local player's party, or declines an outstanding invitation.</summary>
    /// <returns><see langword="true"/> when the leave or decline request was started.</returns>
    public bool Leave()
    {
        if (Waiting)
        {
            return false;
        }

        if (!InParty)
        {
            if (_partyInvited && !_partyInviteLeader.IsEmpty)
            {
                return Decline(_partyInviteLeader);
            }

            SetPartyMessage(Context.Texts.Local("ui.party.not_in_party", "You are not in a party."));
            return false;
        }

        Waiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Local("ui.party.leaving", "Leaving the party...");
        _ = Context.Requests.Run(() =>
            CompletePartyCommandAsync(PartyPending.Leave, EntityKey.Empty, () =>
                Context.Session.Commands.PartyLeaveAsync()
            )
        );
        return true;
    }

    /// <summary>Declines an invitation from a leader.</summary>
    /// <param name="leader">The player that invited the local player.</param>
    /// <returns><see langword="true"/> when the decline request was started.</returns>
    public bool Decline(EntityKey leader)
    {
        if (Waiting || _partyInviteLeader.IsEmpty || leader.IsEmpty || leader != _partyInviteLeader)
        {
            return false;
        }

        _partyPendingTarget = leader;
        Selected = leader;
        _names.Remember(leader);
        Waiting = true;
        _partySince = Environment.TickCount64;
        _partyMessage = Context.Texts.Format(
            "ui.party.declining",
            "Declining {0}'s invitation...",
            _names.Name(leader)
        );
        _ = Context.Requests.Run(() =>
            CompletePartyCommandAsync(PartyPending.Decline, leader, () => Context.Session.Commands.PartyLeaveAsync())
        );
        return true;
    }

    private async Task CompletePartyCommandAsync(
        PartyPending pending,
        EntityKey target,
        Func<Task<ClientCommandResult>> request
    )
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
            Waiting = false;
            _partyPendingTarget = EntityKey.Empty;
            _partyPendingInvite = EntityKey.Empty;
            SetPartyMessage(Context.Texts.Friendly(result.Error!));
            Context.State<ChatLog>().Add(_partyMessage);
            return;
        }

        Waiting = false;
        switch (pending)
        {
            case PartyPending.Invite:
                _partyMessage = Context.Texts.Format(
                    "ui.party.invite_sent",
                    "Invite sent to {0}. Waiting for an answer.",
                    _names.Name(target)
                );
                break;

            case PartyPending.Accept:
                _partyOptimisticAccept = true;
                _partyBeforeOptimistic = [.. _partyMembers];
                _partyLeaderBeforeOptimistic = Leader;
                _partyInvited = false;
                AddPartyMember(target);
                Leader = target;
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
        if (raised is PartyRaised)
        {
            RecordParty(raised);
        }
        else if (raised is PartyRosterRaised)
        {
            RecordPartyRoster(raised);
        }
    }

    private void RecordPartyRoster(in ClientEvent raised)
    {
        _partyMembers.Clear();
        _partyRoster.Clear();
        Leader = raised.Subject;

        foreach (var member in raised.PartyMembers)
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
        Waiting = false;
    }

    private void RecordParty(in ClientEvent raised)
    {
        var changed = raised.Subject;
        var kind = (PartyChangeKind)raised.Detail;
        var self = !Context.Player.Key.IsEmpty && changed == Context.Player.Key;
        if (self)
        {
            _partyOptimisticAccept = false;
            _partyBeforeOptimistic = null;
        }

        switch (kind)
        {
            case PartyChangeKind.Invited when self:
                _partyInvited = true;
                Waiting = false;
                _partyInviteLeader = raised.Target;
                if (!_partyInviteLeader.IsEmpty)
                {
                    Selected = _partyInviteLeader;
                    _names.Remember(_partyInviteLeader);
                }

                SetPartyMessage(
                    _partyInviteLeader.IsEmpty
                        ? Context.Texts.Local(
                            "ui.party.invited",
                            "A party invite arrived. Choose the leader in Nearby and press Accept."
                        )
                        : Context.Texts.Format(
                            "ui.party.invited_by",
                            "{0} invited you to a party. Press Accept or Leave to decline.",
                            _names.Name(_partyInviteLeader)
                        )
                );

                // The window may be closed, and an invitation runs out.
                Context.State<ChatLog>().Add(_partyMessage);
                Context
                    .State<ChatLog>()
                    .Announce(
                        _partyInviteLeader.IsEmpty
                            ? Context.Texts.Local("ui.party.notice_unknown", "Party invitation. Open Party to answer.")
                            : Context.Texts.Format(
                                "ui.party.notice",
                                "{0} invited you to a party. Open Party to answer.",
                                _names.Name(_partyInviteLeader)
                            ),
                        seconds: 6
                    );
                break;

            case PartyChangeKind.Joined when self:
            {
                Waiting = false;
                _partyInvited = false;
                var outgoingInvite = !_partyPendingInvite.IsEmpty;
                var partner = _partyPendingTarget;
                var leader = !raised.Target.IsEmpty ? raised.Target : _partyInviteLeader;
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
                    Leader = leader;
                }
                else if (Leader.IsEmpty)
                {
                    Leader = outgoingInvite || partner.IsEmpty ? Context.Player.Key : partner;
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
                        Leader = raised.Target;
                        AddPartyMember(raised.Target);
                    }

                    if (Leader.IsEmpty)
                    {
                        Leader = changed;
                    }
                }

                break;

            case PartyChangeKind.Left when self:
            case PartyChangeKind.Kicked when self:
            case PartyChangeKind.Disbanded when self:
                ClearPartyRoster();
                Waiting = false;
                _partyPendingTarget = EntityKey.Empty;
                _partyPendingInvite = EntityKey.Empty;
                _partyMessage =
                    kind == PartyChangeKind.Disbanded
                        ? Context.Texts.Local("ui.party.disbanded", "The party disbanded.")
                        : Context.Texts.Local("ui.party.left", "You left the party.");
                break;

            case PartyChangeKind.Left:
            case PartyChangeKind.Kicked:
                _partyMembers.Remove(changed);
                if (Leader == changed)
                {
                    Leader = EntityKey.Empty;
                }

                break;

            case PartyChangeKind.LeaderChanged:
                if (self || _partyMembers.Contains(changed))
                {
                    Leader = !raised.Target.IsEmpty ? raised.Target : changed;
                    _partyMessage = self
                        ? Context.Texts.Local("ui.party.you_lead", "You are now the party leader.")
                        : Context.Texts.Format(
                            "ui.party.leader_changed",
                            "{0} is now the party leader.",
                            _names.Name(Leader)
                        );
                }

                break;

            case PartyChangeKind.Disbanded:
                ClearPartyRoster();
                _partyMessage = Context.Texts.Local("ui.party.disbanded", "The party disbanded.");
                break;

            case PartyChangeKind.Declined when self:
                _partyInvited = false;
                _partyInviteLeader = EntityKey.Empty;
                Waiting = false;
                _partyMessage = Context.Texts.Local("ui.party.declined", "Invitation declined.");
                break;

            case PartyChangeKind.Declined:
                _partyMessage = Context.Texts.Format(
                    "ui.party.invite_declined_by",
                    "{0} declined your party invitation.",
                    _names.Name(changed)
                );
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

            Leader = _partyLeaderBeforeOptimistic;
            _partyOptimisticAccept = false;
            _partyBeforeOptimistic = null;
        }

        Waiting = false;
        _partyPendingTarget = EntityKey.Empty;
        _partyPendingInvite = EntityKey.Empty;
        _partyMessage = message;
    }

    /// <inheritdoc />
    public override bool OnRefused(string reason)
    {
        if (!Waiting && !_partyOptimisticAccept && _partyPendingInvite.IsEmpty)
        {
            return false;
        }

        CompletePartyRefusal(reason);
        return true;
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (!Waiting)
        {
            return;
        }

        if (Environment.TickCount64 - _partySince > 5000)
        {
            Waiting = false;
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
        Leader = EntityKey.Empty;
        _partyPendingInvite = EntityKey.Empty;
        _partyInviteLeader = EntityKey.Empty;
        _partyInvited = false;
        _partyOptimisticAccept = false;
        _partyBeforeOptimistic = null;
    }

    private void SetPartyMessage(string message) => _partyMessage = message;

    /// <summary>Invites the selected player, or says that one has to be chosen.</summary>
    /// <returns><see langword="true"/> when the invite request was started.</returns>
    public bool InviteSelected()
    {
        if (Waiting)
        {
            return false;
        }

        if (Selected.IsEmpty)
        {
            SetPartyMessage(Context.Texts.Local("ui.party.no_target", "Choose a nearby player first."));
            return false;
        }

        return Invite(Selected);
    }

    /// <summary>Accepts the invitation of the selected player, or says that one has to be chosen.</summary>
    /// <returns><see langword="true"/> when the accept request was started.</returns>
    public bool AcceptSelected()
    {
        if (Waiting)
        {
            return false;
        }

        if (Selected.IsEmpty)
        {
            SetPartyMessage(Context.Texts.Local("ui.party.no_leader", "Choose the inviting player in Nearby first."));
            return false;
        }

        return Accept(Selected);
    }

    /// <summary>Declines the invitation that is waiting, if there is one.</summary>
    /// <returns><see langword="true"/> when the decline request was started.</returns>
    public bool DeclineInvite() => !_partyInviteLeader.IsEmpty && Decline(_partyInviteLeader);

    /// <summary>The line that says where the party stands.</summary>
    public string Summary => PartyStatus();

    /// <summary>The health the roster last told of a member, when it told any.</summary>
    /// <param name="member">Who.</param>
    /// <param name="health">What the server said.</param>
    public bool TryGetRosterMember(EntityKey member, out ClientPartyMember health) =>
        _partyRoster.TryGetValue(member, out health) && (health.MaxHp > 0 || health.Hp > 0);

    private string PartyStatus()
    {
        if (Waiting)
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
                "A party invite arrived. Choose the leader in Nearby and press Accept."
            );
        }

        return InParty
            ? Context.Texts.Local("ui.party.hint", "Choose a nearby player to invite, or press Leave.")
            : Context.Texts.Local("ui.party.hint_none", "Choose a nearby player and press Invite.");
    }
}
