using CryBits.Networking.Abstractions;
using CryBits.Persistence.Records;

namespace CryBits.Server.Zones;

/// <summary>Records when characters join or leave a zone for development replays.</summary>
internal interface IPlayerRecordingSink
{
    void Joined(SessionId session, CharacterRecord character);

    void Left(SessionId session);
}
