using CryBits.Content;
using Spectre.Console.Cli;

namespace CryBits.Cli.Infrastructure;

/// <summary>
/// A small constructor-injection registrar for the command app.
/// </summary>
/// <remarks>
/// The CLI keeps dependency injection explicit: <see cref="Program"/> composes the graph once and
/// registers instances, and commands receive their collaborators through constructors. No static
/// service locator and no mutable global state is used.
/// </remarks>
public sealed class TypeRegistrar : ITypeRegistrar
{
    private readonly Dictionary<Type, Func<object>> _registrations = [];

    /// <summary>Registers a type constructed with its parameterless constructor.</summary>
    /// <param name="service">The service type.</param>
    /// <param name="implementation">The implementation type.</param>
    public void Register(Type service, Type implementation) =>
        // The command app registers each configured command type after composition. A pre-registered
        // instance is the more specific registration and must win, so Register never overwrites it.
        _registrations.TryAdd(
            service,
            () => Activator.CreateInstance(implementation)
                ?? throw new InvalidOperationException(
                    FormattableString.Invariant($"The type '{implementation.FullName}' cannot be constructed.")));

    /// <summary>Registers an existing instance.</summary>
    /// <param name="service">The service type.</param>
    /// <param name="implementation">The instance.</param>
    public void RegisterInstance(Type service, object implementation) =>
        _registrations[service] = () => implementation;

    /// <summary>Registers a lazy factory.</summary>
    /// <param name="service">The service type.</param>
    /// <param name="factory">The factory.</param>
    public void RegisterLazy(Type service, Func<object> factory) =>
        _registrations[service] = factory;

    /// <inheritdoc />
    public ITypeResolver Build() => new TypeResolver(new Dictionary<Type, Func<object>>(_registrations));
}

/// <summary>Resolves command dependencies from a fixed registration table.</summary>
public sealed class TypeResolver : ITypeResolver
{
    private readonly Dictionary<Type, Func<object>> _registrations;

    /// <summary>Creates the resolver.</summary>
    /// <param name="registrations">The registration table.</param>
    public TypeResolver(Dictionary<Type, Func<object>> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        _registrations = registrations;
    }

    /// <inheritdoc />
    public object? Resolve(Type? type)
    {
        if (type is null)
        {
            return null;
        }

        if (_registrations.TryGetValue(type, out var factory))
        {
            return factory();
        }

        // Spectre asks for optional collections such as IEnumerable<IHelpProvider>. An empty
        // collection keeps those optional hooks optional instead of failing the command app.
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return Array.CreateInstance(type.GetGenericArguments()[0], 0);
        }

        return type.IsAbstract || type.IsInterface ? null : Activator.CreateInstance(type);
    }
}
