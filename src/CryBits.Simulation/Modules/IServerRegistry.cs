using CryBits.Contracts.Modules;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Modules;

/// <summary>
/// What one feature collects from the server parts of modules, such as its handlers. The feature adds its
/// own methods to <see cref="ServerBuilder"/> and reads what it collected from <see cref="ServerModel"/>.
/// </summary>
public interface IServerRegistry
{
    /// <summary>Checks what was registered, once every module is configured.</summary>
    /// <param name="game">The finished game.</param>
    /// <exception cref="ModuleException">A registration is wrong.</exception>
    void Complete(GameModel game);

    /// <summary>Whether something here handles the effect, condition or event command.</summary>
    /// <param name="type">The record type.</param>
    bool Handles(Type type);

    /// <summary>Shares with a new world what systems look up there.</summary>
    /// <param name="world">The world of one zone.</param>
    void Attach(World world)
    {
    }
}
