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
/// A command a player sent, as a system reads it. The engine fills the actor and the sequence, so a module
/// never trusts a client for either.
/// </summary>
/// <param name="Actor">The sending player's entity.</param>
/// <param name="Sequence">The client sequence the command carried, echoed by a rejection.</param>
/// <param name="Command">What they asked for. Everything in it still has to be checked.</param>
public readonly record struct PlayerCommand<T>(EntityHandle Actor, uint Sequence, T Command)
    where T : struct;

/// <summary>
/// A command that knows which values no client may send. Ingress calls it once, after it checked the actor and
/// the sequence and before any system sees the command.
/// </summary>
public interface ICheckedCommand
{
    /// <summary>Throws <see cref="CryBits.Contracts.Common.CommandValidationException"/> to refuse the command.</summary>
    void Check();
}

/// <summary>The audience values a <c>ModuleEvent</c> envelope can name.</summary>
/// <remarks>Wire data: append only and never renumber an existing value.</remarks>
public static class ModuleEventAudience
{
    /// <summary>Every observer of the zone receives the event.</summary>
    public const byte Zone = 0;

    /// <summary>Only the player named by the envelope target receives the event.</summary>
    public const byte Player = 1;
}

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
