using CryBits.Client.Commands;
using CryBits.Gameplay.Shared.Cutscenes;

namespace CryBits.Client.Cutscenes;

/// <summary>Stops watching the current cutscene.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class CutsceneSender(IClientCommandConnection connection)
{
    /// <summary>Stops watching the cutscene.</summary>
    public Task<ClientCommandResult> SkipCutsceneAsync(CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new SkipCutscene(), cancellationToken);
}
