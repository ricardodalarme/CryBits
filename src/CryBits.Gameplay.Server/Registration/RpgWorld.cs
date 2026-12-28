using System.Reflection;
using CryBits.Contracts.Modules;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Registration;

/// <summary>
/// Worlds that hold the built-in components. It keeps one component list across the server, the simulation
/// harness and tests instead of hand-copied <c>Register</c> calls.
/// </summary>
public static class RpgWorld
{
    /// <summary>Creates a world with every component of <see cref="RpgShared"/> registered.</summary>
    /// <param name="tick">The tick the world starts on.</param>
    /// <returns>A new world containing the built-in component columns.</returns>
    public static World Create(Tick tick = default)
    {
        var world = new World(tick);
        world.Components.RegisterBuiltInComponents();
        return world;
    }

    /// <summary>Registers every component published by <see cref="RpgShared"/>.</summary>
    /// <param name="registry">The registry of an empty world.</param>
    public static void RegisterBuiltInComponents(this ComponentRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        RpgShared.VisitComponents(new Registrar(registry));
    }

    private sealed class Registrar(ComponentRegistry registry) : IComponentVisitor
    {
        public void Component<T>(string name, ushort number)
            where T : unmanaged =>
            // [Component(Saved = true)] is what the production registry reads too. The other built-in
            // components that persist have their own place in the character save.
            registry.Register<T>(
                number,
                typeof(T).GetCustomAttribute<ComponentAttribute>() is { Saved: true } ? name : null
            );
    }
}
