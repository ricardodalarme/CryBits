using System.Text;
using CryBits.Client.Commands;
using CryBits.Core.Collections;
using CryBits.Gameplay.Shared.Chat;

namespace CryBits.Client.Chat;

/// <summary>Sends chat lines and whispers.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class ChatSender(IClientCommandConnection connection)
{
    /// <summary>Sends a chat line to nearby players, or one that starts with a command.</summary>
    public Task<ClientCommandResult> SendChatAsync(string message, CancellationToken cancellationToken = default) =>
        SendLineAsync(ChatChannel.Local, string.Empty, message, cancellationToken);

    /// <summary>Sends a private line to one player.</summary>
    public Task<ClientCommandResult> SendWhisperAsync(
        string to,
        string message,
        CancellationToken cancellationToken = default
    ) => SendLineAsync(ChatChannel.Private, to, message, cancellationToken);

    private async Task<ClientCommandResult> SendLineAsync(
        ChatChannel channel,
        string to,
        string message,
        CancellationToken cancellationToken
    )
    {
        if (!connection.IsLive)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return ClientCommandResult.Fail("A message is required.");
        }

        // The wire and the simulation hold 256 bytes; sending more would cut the line without a word.
        if (Encoding.UTF8.GetByteCount(message) > FixedString256.Capacity)
        {
            return ClientCommandResult.Fail("That message is too long.");
        }

        return await connection
            .SendModuleCommandAsync(new SendChat(channel, message, to), cancellationToken)
            .ConfigureAwait(false);
    }
}
