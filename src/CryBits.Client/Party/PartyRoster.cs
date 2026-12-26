using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Party;
using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Party;

/// <summary>Who is in the local player's party, for windows and keys that treat allies differently.</summary>
public sealed class PartyRoster(ScreenContext context) : ScreenPart(context)
{
    private readonly List<EntityKey> _members = [];

    /// <summary>The one of this window list.</summary>
    public static PartyRoster Of(ScreenContext context) => context.Shared(static c => new PartyRoster(c));

    /// <summary>The other members, in the order the server lists them.</summary>
    public IReadOnlyList<EntityKey> Others => _members;

    /// <summary>Whether a character is another member of the party.</summary>
    /// <param name="key">Its durable identity.</param>
    public bool Contains(EntityKey key) => _members.Contains(key);

    /// <summary>
    /// Forgets the party. The server drops a player who disconnects and does not tell them, so signing in
    /// starts without one.
    /// </summary>
    public void Clear() => _members.Clear();

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        var self = Context.Player.Key;
        if (raised.Kind == ClientEventKind.PartyRoster)
        {
            _members.Clear();
            foreach (var member in raised.PartyMembers)
            {
                if (!member.Key.IsEmpty && member.Key != self)
                {
                    _members.Add(member.Key);
                }
            }
        }
        else if (raised.Kind == ClientEventKind.Party)
        {
            var kind = (PartyChangeKind)raised.Detail;
            if (kind == PartyChangeKind.Disbanded
                || (raised.Subject == self && kind is PartyChangeKind.Left or PartyChangeKind.Kicked))
            {
                _members.Clear();
            }
            else if (kind is PartyChangeKind.Left or PartyChangeKind.Kicked)
            {
                _members.Remove(raised.Subject);
            }
        }
    }
}
