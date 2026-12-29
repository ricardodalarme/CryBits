using CryBits.Client.Commands;

namespace CryBits.Client.Modules;

/// <summary>Sends a module binding's command through the session's outgoing connection.</summary>
/// <param name="commands">The session's outgoing connection.</param>
public sealed class ModuleCommandSink(IClientCommandConnection commands) : ICommandSink
{
    /// <inheritdoc />
    public void Send<T>(in T command)
        where T : struct => commands.SendModuleCommand(command);
}
