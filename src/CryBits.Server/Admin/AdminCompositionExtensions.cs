using CryBits.Server.Admin.Commands;
using CryBits.Server.Admin.Reports;
using CryBits.Server.Admin.Roles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CryBits.Server.Admin;

/// <summary>Registers the administrative command handlers and service.</summary>
public static class AdminCompositionExtensions
{
    /// <summary>Adds the built-in administrative command handlers and <see cref="IAdminService"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddCryBitsAdmin(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IAdminAuthorization, RoleAdminAuthorization>();
        services.TryAddSingleton<AdminPlayers>();
        services.TryAddSingleton<ReportBoard>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, StatusCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, SessionsCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, ResetAccountCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, KickCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, BanCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, UnbanCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, MuteCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, UnmuteCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, TeleportCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, AnnounceCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, SaveAllCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, ReloadContentCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, PauseCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, ResumeCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, StepCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, ReportCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, ReportsCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, AssignRoleCommand>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<AdminCommandHandler, RevokeRoleCommand>());
        services.TryAddSingleton<IAdminService, AdminService>();
        return services;
    }
}
