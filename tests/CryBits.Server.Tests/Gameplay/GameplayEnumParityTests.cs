using CryBits.Protocol.Commands;
using CryBits.Protocol.Messages;
using ContractChatChannel = CryBits.Simulation.Contracts.Commands.ChatChannel;
using ContractCommandRejectionReason = CryBits.Simulation.Contracts.Commands.CommandRejectionReason;
using ContractDirection = CryBits.Core.Math.Direction;
using ContractEquipmentSlot = CryBits.Content.Definitions.EquipmentSlot;
using ContractMovementMode = CryBits.Simulation.Contracts.Components.MovementMode;
using ContractPartyChangeKind = CryBits.Simulation.Contracts.Events.PartyChangeKind;

namespace CryBits.Server.Tests.Gameplay;

/// <summary>
/// The generated wire enums are copied values, not a project reference. This
/// cross-assembly check fails if a W3-B enum is appended or renumbered without
/// updating <c>protocol/*.cbs</c>.
/// </summary>
public sealed class GameplayEnumParityTests
{
    [Fact]
    public void Direction_MatchesTheCoreContract()
    {
        AssertParity<WireDirection, ContractDirection>();
    }

    [Fact]
    public void MovementMode_MatchesTheContractsEnum()
    {
        AssertParity<WireMovementMode, ContractMovementMode>();
    }

    [Fact]
    public void EquipmentSlot_MatchesTheContentEnum()
    {
        AssertParity<WireEquipmentSlot, ContractEquipmentSlot>();
    }

    [Fact]
    public void ChatChannel_MatchesTheContractsEnum()
    {
        AssertParity<WireChatChannel, ContractChatChannel>();
    }

    [Fact]
    public void CommandRejectionReason_MatchesTheContractsEnum()
    {
        AssertParity<WireCommandRejectionReason, ContractCommandRejectionReason>();
    }

    [Fact]
    public void PartyChangeKind_MatchesTheContractsEnum()
    {
        AssertParity<WirePartyChangeKind, ContractPartyChangeKind>();
    }

    [Fact]
    public void Attribute_MatchesTheContentEnum()
    {
        AssertParity<WireAttribute, CryBits.Content.Definitions.AttributeKind>();
    }

    [Fact]
    public void EveryW3BCommand_HasOneGeneratedMessageId()
    {
        Assert.Equal(20, Enum.GetValues<GameplayCommandKind>().Length);

        var ids = new HashSet<ushort>();
        foreach (GameplayCommandKind kind in Enum.GetValues<GameplayCommandKind>())
        {
            Assert.True(ids.Add(GameplayCommandIds.MessageId(kind)), kind.ToString());
        }
    }

    private static void AssertParity<TWire, TContract>()
        where TWire : struct, Enum
        where TContract : struct, Enum
    {
        var wire = Enum.GetValues<TWire>()
            .Select(static value => (Name: value.ToString(), Value: Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(static pair => pair.Value)
            .ToArray();
        var contract = Enum.GetValues<TContract>()
            .Select(static value => (Name: value.ToString(), Value: Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(static pair => pair.Value)
            .ToArray();

        Assert.Equal(contract, wire);
    }
}
