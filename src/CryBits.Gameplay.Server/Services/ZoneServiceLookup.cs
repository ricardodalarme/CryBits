using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Server.Services;

/// <summary>
/// Resolves per-zone services for built-in feature modules without introducing a dependency back on
/// <c>Registration</c>.
/// </summary>
public static class ZoneServiceLookup
{
    /// <summary>Resolves a required zone service, throwing when it is missing.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="services">The zone's service provider.</param>
    /// <exception cref="ModuleException">The service is not provided.</exception>
    public static T Require<T>(IServiceProvider services)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetService(typeof(T)) as T
            ?? throw new ModuleException($"RpgServer: zone services do not provide {typeof(T).Name}.");
    }

    /// <summary>Resolves an optional reference-type zone service.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="services">The zone's service provider.</param>
    public static T? Optional<T>(IServiceProvider services)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetService(typeof(T)) as T;
    }

    /// <summary>Resolves an optional value-type zone service.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="services">The zone's service provider.</param>
    public static T? OptionalValue<T>(IServiceProvider services)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetService(typeof(T)) is T value ? value : null;
    }
}
