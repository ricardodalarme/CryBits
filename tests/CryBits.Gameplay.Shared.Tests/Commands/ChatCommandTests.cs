using CryBits.Gameplay.Shared.Chat;
using CryBits.Contracts.Common;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Tests.Commands;

/// <summary>
/// Verifies that a chat command compares by its bounded text: two commands carrying the same bytes are
/// the same request, and a command carrying a different message is not.
/// </summary>
public sealed class ChatCommandTests
{
    private static readonly EntityHandle Actor = new(1, 2);

    /// <summary>Record equality follows the <see cref="FixedString256"/> contents.</summary>
    [Fact]
    public void Chat_commands_with_the_same_text_are_equal()
    {
        var first = new ChatCommand(Actor, 5, ChatChannel.Global, FixedString256.From("server down"), default);
        var second = new ChatCommand(Actor, 5, ChatChannel.Global, FixedString256.From("server down"), default);

        Assert.Equal(first, second);
        Assert.True(first == second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    /// <summary>A different message, channel, name, or sequence makes the command a different request.</summary>
    [Fact]
    public void Chat_commands_with_different_text_or_channel_are_not_equal()
    {
        var baseline = new ChatCommand(Actor, 5, ChatChannel.Global, FixedString256.From("hello"), default);

        Assert.NotEqual(baseline, new ChatCommand(Actor, 5, ChatChannel.Global, FixedString256.From("hello!"), default));
        Assert.NotEqual(baseline, new ChatCommand(Actor, 5, ChatChannel.Local, FixedString256.From("hello"), default));
        Assert.NotEqual(baseline, new ChatCommand(Actor, 6, ChatChannel.Global, FixedString256.From("hello"), default));
        Assert.NotEqual(
            baseline,
            new ChatCommand(Actor, 5, ChatChannel.Private, FixedString256.From("hello"), FixedString64.From("alice")));
    }

    /// <summary>Text longer than the bounded capacity truncates to the same stored bytes.</summary>
    [Fact]
    public void Chat_commands_with_the_same_truncated_text_are_equal()
    {
        var longText = new string('a', FixedString256.Capacity + 32);

        var truncated = new ChatCommand(Actor, 1, ChatChannel.Local, FixedString256.From(longText), default);
        var exact = new ChatCommand(Actor, 1, ChatChannel.Local, FixedString256.From(new string('a', FixedString256.Capacity)), default);

        Assert.Equal(FixedString256.Capacity, truncated.Message.Length);
        Assert.Equal(truncated, exact);
    }

    /// <summary>The cap is 256 bytes, so a multi-byte message holds fewer characters than the byte count.</summary>
    [Fact]
    public void Chat_text_is_capped_at_256_bytes_not_characters()
    {
        var multibyte = new string('é', 200);

        var command = new ChatCommand(Actor, 1, ChatChannel.Local, FixedString256.From(multibyte), default);

        Assert.Equal(FixedString256.Capacity, command.Message.Length);
        Assert.Equal(FixedString256.Capacity / 2, command.Message.ToString().Length);
    }

    /// <summary>
    /// The contract accepts <see cref="ChatChannel.System"/> so server notices share the type. A client
    /// sending it is not a construction error: gameplay rejects it with
    /// <see cref="CommandRejectionReason.Unauthorized"/> and emits a rejection event.
    /// </summary>
    [Fact]
    public void The_system_channel_constructs_for_server_notices()
    {
        var notice = new ChatCommand(
            Actor,
            1,
            ChatChannel.System,
            FixedString256.From("server restarting"),
            default);

        Assert.Equal(ChatChannel.System, notice.Channel);
        Assert.Equal(FixedString256.From("server restarting"), notice.Message);
    }
}
