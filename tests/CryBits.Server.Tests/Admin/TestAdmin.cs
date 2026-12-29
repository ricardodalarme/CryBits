using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin;
using CryBits.Server.Metrics;
using CryBits.Server.Moderation;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Tests.Admin;

/// <summary>Composes <see cref="AdminService"/> through DI for unit tests.</summary>
internal static class TestAdmin
{
    public static AdminService Create(
        ISessionManager sessions,
        IWorldRuntime world,
        IAccountRecoveryService? recovery = null,
        IAdminAuthorization? authorization = null,
        ILogger<AdminService>? logger = null,
        IPersistenceStoreFactory? store = null,
        IBanService? bans = null,
        ModerationCache? moderation = null,
        AdminTeleportQueue? teleports = null,
        TickCharacterPersistence? tickPersistence = null,
        ContentHost? content = null,
        IContentReloadSource? reloadSource = null,
        ServerTelemetry? telemetry = null,
        TimeProvider? timeProvider = null,
        ITickControl? tickControl = null,
        bool development = false,
        StaffProfileRefreshQueue? staffProfiles = null
    )
    {
        var services = new ServiceCollection();
        services.AddSingleton(sessions);
        services.AddSingleton(world);
        if (recovery is not null)
        {
            services.AddSingleton(recovery);
        }

        if (authorization is not null)
        {
            services.AddSingleton(authorization);
        }

        if (logger is not null)
        {
            services.AddSingleton(logger);
        }

        if (store is not null)
        {
            services.AddSingleton(store);
        }

        if (bans is not null)
        {
            services.AddSingleton(bans);
        }

        if (moderation is not null)
        {
            services.AddSingleton(moderation);
        }

        if (teleports is not null)
        {
            services.AddSingleton(teleports);
        }

        if (tickPersistence is not null)
        {
            services.AddSingleton(tickPersistence);
        }

        if (content is not null)
        {
            services.AddSingleton(content);
        }

        if (reloadSource is not null)
        {
            services.AddSingleton(reloadSource);
        }

        if (telemetry is not null)
        {
            services.AddSingleton(telemetry);
        }

        if (timeProvider is not null)
        {
            services.AddSingleton(timeProvider);
        }

        if (tickControl is not null)
        {
            services.AddSingleton(tickControl);
        }

        if (staffProfiles is not null)
        {
            services.AddSingleton(staffProfiles);
        }

        services.AddSingleton(
            Microsoft.Extensions.Options.Options.Create(new ServerOptions { Development = development })
        );
        services.AddCryBitsAdmin();
        return (AdminService)services.BuildServiceProvider().GetRequiredService<IAdminService>();
    }
}
