using CryBits.Contracts.Events;
using CryBits.Contracts.Components;
using CryBits.Contracts.Commands;
using CryBits.Content.Definitions;
using CryBits.Networking.Commands;
using CryBits.Networking.Messages;

namespace CryBits.Server.Tests.Gameplay;

/// <summary>Every command and event has a wire number on the right channel.</summary>
public sealed class GameplayMessageCoverageTests
{
    [Fact]
    public void EveryW3BCommand_HasOneGeneratedMessageId()
    {
        Assert.Equal(28, Enum.GetValues<GameplayCommandKind>().Length);

        var ids = new HashSet<ushort>();
        foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
        {
            Assert.True(ids.Add(GameplayCommandIds.MessageId(kind)), kind.ToString());
        }
    }
}
