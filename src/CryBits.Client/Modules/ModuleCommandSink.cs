using CryBits.Client.Session;

namespace CryBits.Client.Modules;

/// <summary>Sends a module binding's command through the session's command queue.</summary>
/// <param name="commands">The session's commands.</param>
public sealed class ModuleCommandSink(ClientCommands commands) : ICommandSink
{
    /// <inheritdoc />
    public void Send<T>(in T command)
        where T : struct => commands.SendModuleCommand(command);
}
