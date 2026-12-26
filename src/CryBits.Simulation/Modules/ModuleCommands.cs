using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Modules;

/// <summary>Shared helpers for the commands a game's modules receive.</summary>
public static class ModuleCommands
{
    /// <summary>Rejects one module command and emits the rejection fact for the current tick.</summary>
    /// <typeparam name="T">The module command type.</typeparam>
    /// <param name="context">The tick the system is running in.</param>
    /// <param name="command">The command the engine decoded and the system refused.</param>
    /// <param name="reason">The stable reason the command changed nothing.</param>
    /// <remarks>
    /// The command already carries the actor the server resolved and the client sequence; using this helper
    /// keeps every rejection event consistent with the engine's command paths.
    /// </remarks>
    public static void Reject<T>(
        in SystemContext context,
        in PlayerCommand<T> command,
        CommandRejectionReason reason)
        where T : struct =>
        context.Events?.Emit(new CommandRejectedEvent(
            command.Actor,
            command.Sequence,
            reason,
            context.Tick.Tick));

    /// <summary>Rejects one module command with words of the game's own.</summary>
    /// <typeparam name="T">The module command type.</typeparam>
    /// <param name="context">The tick the system is running in.</param>
    /// <param name="command">The command the system refused.</param>
    /// <param name="textKey">The localization key of what the player is told.</param>
    public static void Reject<T>(
        in SystemContext context,
        in PlayerCommand<T> command,
        string textKey)
        where T : struct
    {
        var text = RefusalText.From(textKey);
        context.Events?.Emit(new CommandRejectedEvent(
            command.Actor,
            command.Sequence,
            CommandRejectionReason.Custom,
            context.Tick.Tick,
            text));
    }
}
