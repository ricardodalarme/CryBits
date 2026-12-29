using CryBits.Client.Commands;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Events;

namespace CryBits.Client.Dialogues;

/// <summary>Answers conversations and map events.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class DialogueSender(IClientCommandConnection connection)
{
    /// <summary>Answers the open conversation node, or leaves it with <see cref="ChooseDialogue.Leave"/>.</summary>
    public Task<ClientCommandResult> ChooseDialogueAsync(
        int node,
        int choice,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new ChooseDialogue(node, choice), cancellationToken);

    /// <summary>Uses the map event with this index.</summary>
    public Task<ClientCommandResult> UseEventAsync(int placement, CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new UseEvent(placement), cancellationToken);

    /// <summary>Reads on from, or answers, what a map event shows.</summary>
    public Task<ClientCommandResult> AnswerEventAsync(
        int step,
        int choice,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new AnswerEvent(step, choice), cancellationToken);
}
