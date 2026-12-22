using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Modules;

/// <summary>
/// The shared part of a feature: its definitions, components, commands and events. Both the server and the
/// client add it, so it holds no rules.
/// </summary>
public interface IGameModule
{
    /// <summary>Registers what the feature adds.</summary>
    void Configure(GameBuilder game);
}

/// <summary>
/// A command a player sent, as a system reads it. The engine fills the actor, so a module never trusts a
/// client for it.
/// </summary>
/// <param name="Actor">The sending player's entity.</param>
/// <param name="Command">What they asked for. Everything in it still has to be checked.</param>
public readonly record struct PlayerCommand<T>(EntityHandle Actor, T Command)
    where T : struct;

/// <summary>An event a system emits for one player only.</summary>
/// <param name="Player">The player's entity.</param>
/// <param name="Event">What happened.</param>
public readonly record struct ToPlayer<T>(EntityHandle Player, T Event)
    where T : struct;

/// <summary>An event a system emits for every player in the zone.</summary>
/// <param name="Event">What happened.</param>
public readonly record struct ToZone<T>(T Event)
    where T : struct;

/// <summary>Visits commands or events with their types, without reflection.</summary>
public interface IContractVisitor
{
    /// <summary>Called once per contract, in ascending number order.</summary>
    void Contract<T>(string name, ushort number)
        where T : struct, IWireContract<T>;
}

/// <summary>A startup error. The message names the module.</summary>
public sealed class ModuleException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Visits every component of a game with its type, without reflection.</summary>
public interface IComponentVisitor
{
    /// <summary>Called once per component, in ascending number order.</summary>
    void Component<T>(string name, ushort number)
        where T : unmanaged;
}
