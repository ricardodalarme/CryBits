using CryBits.Client.Screens;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Client.Party;

/// <summary>Who is in the local player's party, for windows and keys that treat allies differently.</summary>
public sealed class PartyRoster(ScreenContext context) : ScreenPart(context)
{
    private readonly List<EntityKey> _members = [];

    /// <summary>The other members, in the order the server lists them.</summary>
    public IReadOnlyList<EntityKey> Others => _members;

    /// <summary>Whether a character is another member of the party.</summary>
    /// <param name="key">Its durable identity.</param>
    public bool Contains(EntityKey key) => _members.Contains(key);

    internal void Read(PartyRosterRaised roster)
    {
        var self = Context.Player.Key;
        _members.Clear();
        foreach (var member in roster.PartyMembers)
        {
            if (!member.Key.IsEmpty && member.Key != self)
            {
                _members.Add(member.Key);
            }
        }
    }

    internal void Read(PartyRaised party)
    {
        var self = Context.Player.Key;
        var kind = party.Change;
        if (
            kind == PartyChangeKind.Disbanded
            || (party.Subject == self && kind is PartyChangeKind.Left or PartyChangeKind.Kicked)
        )
        {
            _members.Clear();
        }
        else if (kind is PartyChangeKind.Left or PartyChangeKind.Kicked)
        {
            _members.Remove(party.Subject);
        }
    }
}
