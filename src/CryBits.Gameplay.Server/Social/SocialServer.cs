using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Shared.Social;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Social;

/// <summary>The server part of profiles: its system and who is told what was seen.</summary>
public sealed class SocialServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new ProfileSystem(
                (IChatModerationQuery?)services.GetService(typeof(IChatModerationQuery))
            ))
            .SendEvent<PlayerInspectedEvent, InspectionNotice>(Show);
    }

    private static bool Show(in PlayerInspectedEvent fact, IEventViewer viewer, out InspectionNotice notice)
    {
        notice = new InspectionNotice(
            fact.Viewer,
            fact.Name.ToString() ?? string.Empty,
            fact.Class,
            fact.Title.ToString() ?? string.Empty,
            fact.Level,
            fact.ShowsEquipment,
            fact.Items,
            fact.About.ToString() ?? string.Empty,
            fact.Tick
        );
        return fact.Viewer == viewer.Player && viewer.Sees(fact.Viewer);
    }
}
