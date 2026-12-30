using CryBits.Server.Moderation;
using CryBits.Server.Saving;
using CryBits.Server.Zones;

namespace CryBits.Server.Admin.Commands;

/// <summary>Lifts a mute from an account.</summary>
internal sealed class UnmuteCommand : MuteCommand
{
    public UnmuteCommand(
        AdminPlayers players,
        ModerationCache? moderation = null,
        IPersistenceStoreFactory? store = null,
        TimeProvider? timeProvider = null,
        ContentHost? content = null
    )
        : base(players, moderation, store, timeProvider, muted: false, content) { }
}
