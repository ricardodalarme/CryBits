using CryBits.Client.Composition;
using CryBits.Client.Composition.Audio;
using CryBits.Client.Host.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Client.Host;

/// <summary>
/// Registers the hosted client loop.
/// </summary>
/// <remarks>
/// The startup and shutdown steps are registered individually rather than as one composite, so a host (or a
/// test) can replace or add a single step without rewriting the sequence. The order is the registration
/// order within a startup stage and the registration order for shutdown.
/// </remarks>
public static class ClientHostExtensions
{
    /// <summary>Adds the client lifecycle and the hosted loop.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddCryBitsClientHost(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ClientInputController>();
        services.AddSingleton<DefaultClientStartupSteps>();
        services.AddSingleton<DefaultClientShutdownSteps>();

        services.AddSingleton<IClientThreadDispatcher>(_ => new DedicatedClientThreadDispatcher());

        RegisterStartupSteps(services);
        RegisterShutdownSteps(services);

        services.AddSingleton<ClientHostRuntime>();
        services.AddHostedService(provider => provider.GetRequiredService<ClientHostRuntime>());

        return services;
    }

    /// <summary>The number of default startup steps.</summary>
    public const int StartupStepCount = 5;

    /// <summary>The number of default shutdown steps.</summary>
    public const int ShutdownStepCount = 7;

    private static void RegisterStartupSteps(IServiceCollection services)
    {
        for (var index = 0; index < StartupStepCount; index++)
        {
            int captured = index;
            services.AddSingleton<IClientStartupStep>(
                provider => provider.GetRequiredService<DefaultClientStartupSteps>()[captured]);
        }
    }

    private static void RegisterShutdownSteps(IServiceCollection services)
    {
        for (var index = 0; index < ShutdownStepCount; index++)
        {
            int captured = index;
            services.AddSingleton<IClientShutdownStep>(
                provider => provider.GetRequiredService<DefaultClientShutdownSteps>()[captured]);
        }
    }

    /// <summary>Validates the client options and throws on the first failure set.</summary>
    /// <param name="configuration">The configuration root.</param>
    /// <returns>The validated options.</returns>
    /// <exception cref="OptionsValidationException">The configuration is invalid.</exception>
    /// <remarks>
    /// Validation runs before the host is built so a missing content service, token, or certificate trust
    /// decision is a startup failure instead of a first-frame failure after the window appeared.
    /// </remarks>
    public static ClientCompositionOptions ValidateClientOptions(
        this Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        ClientCompositionOptions options =
            configuration.GetSection(ClientCompositionOptions.SectionName).Get<ClientCompositionOptions>()
            ?? new ClientCompositionOptions();

        ValidateOptionsResult result = new ClientCompositionOptionsValidator().Validate(null, options);
        if (result.Failed)
        {
            throw new OptionsValidationException(
                ClientCompositionOptions.SectionName,
                typeof(ClientCompositionOptions),
                result.Failures ?? []);
        }

        return options;
    }

    /// <summary>Adds a logging filter that keeps the content token out of structured output.</summary>
    /// <param name="builder">The host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddClientLogging(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.AddFilter("CryBits.Client", LogLevel.Information);
        return builder;
    }
}
