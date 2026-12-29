using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Server.Accounts;

namespace CryBits.Server.Setup;

/// <summary>Reports a released character to the world-scoped party registry.</summary>
public sealed class PartySessionPresence : ISessionPresenceSink
{
    /// <summary>Creates the seam over the world-scoped party registry.</summary>
    /// <param name="parties">The registry every zone's party system shares.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parties"/> is <see langword="null"/>.</exception>
    public PartySessionPresence(PartyRegistry parties)
    {
        Parties = parties ?? throw new ArgumentNullException(nameof(parties));
    }

    /// <summary>The registry this seam reports to.</summary>
    public PartyRegistry Parties { get; }

    /// <inheritdoc />
    public bool SessionReleased(EntityKey characterKey, Tick tick) => Parties.SetOffline(characterKey, tick);
}
