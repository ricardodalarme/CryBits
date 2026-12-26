using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Progression;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class ProgressionServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<AllocateStat, AllocateStatCommand>(Allocate)
            .SendEvent<ExperienceAwardedEvent>(static (in ExperienceAwardedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity))
            .SendEvent<LevelUpEvent>(static (in LevelUpEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }

    private static AllocateStatCommand Allocate(PlayerCommand<AllocateStat> c) =>
        string.IsNullOrEmpty(c.Command.Stat)
            ? new AllocateStatCommand(c.Actor, c.Sequence, c.Command.Attribute)
            : new AllocateStatCommand(c.Actor, c.Sequence, c.Command.Stat);
}
