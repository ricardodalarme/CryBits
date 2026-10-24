using CryBits.Client.Runtime.Events;
using CryBits.Client.Runtime.Replication;
using CryBits.Presentation.Views;
using CryBits.Protocol.Snapshots;
using ClientChatChannel = CryBits.Client.Runtime.Events.ChatChannel;
using ClientPartyChange = CryBits.Client.Runtime.Events.PartyChangeKind;
using ClientRejectionReason = CryBits.Client.Runtime.Events.CommandRejectionReason;
using PresentationKind = CryBits.Presentation.Views.EntityKind;
using ProtocolKind = CryBits.Protocol.Snapshots.EntityKind;
using SimChatChannel = CryBits.Simulation.Contracts.Commands.ChatChannel;
using SimPartyChange = CryBits.Simulation.Contracts.Events.PartyChangeKind;
using SimRejectionReason = CryBits.Simulation.Contracts.Commands.CommandRejectionReason;
using SimulationMode = CryBits.Simulation.Contracts.Components.MovementMode;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// The presentation mirrors of wire data must stay numerically identical to their sources.
/// </summary>
/// <remarks>
/// The presentation package cannot reference the protocol or the simulation contracts, so it redeclares
/// the wire-adjacent enums and ids. These tests are the contract that keeps the copies honest.
/// </remarks>
public sealed class ProtocolParityTests
{
    [Fact]
    public void PresentationEntityKind_MirrorsTheWireKind()
    {
        ProtocolKind[] wire = Enum.GetValues<ProtocolKind>();
        PresentationKind[] mirrored = Enum.GetValues<PresentationKind>();

        Assert.Equal(wire.Length, mirrored.Length);

        foreach (ProtocolKind kind in wire)
        {
            var copy = (PresentationKind)(byte)kind;

            Assert.True(Enum.IsDefined(copy), $"Presentation kind {kind} ({kind}) is missing.");
            Assert.Equal(kind.ToString(), copy.ToString());
            Assert.Equal((byte)kind, (byte)copy);
        }
    }

    [Fact]
    public void PresentationMovementPace_MirrorsTheSimulationMode()
    {
        SimulationMode[] simulation = Enum.GetValues<SimulationMode>();
        MovementPace[] mirrored = Enum.GetValues<MovementPace>();

        Assert.Equal(simulation.Length, mirrored.Length);

        foreach (SimulationMode mode in simulation)
        {
            var copy = (MovementPace)(int)mode;

            Assert.True(Enum.IsDefined(copy), $"Presentation pace {mode} ({mode}) is missing.");
            Assert.Equal(mode.ToString(), copy.ToString());
            Assert.Equal((int)mode, (int)copy);
        }
    }

    [Fact]
    public void EventChatChannel_MirrorsTheContractEnum()
    {
        AssertNumericParity<SimChatChannel, ClientChatChannel>();
    }

    [Fact]
    public void EventPartyChangeKind_MirrorsTheContractEnum()
    {
        AssertNumericParity<SimPartyChange, ClientPartyChange>();
    }

    [Fact]
    public void EventCommandRejectionReason_MirrorsTheContractEnum()
    {
        AssertNumericParity<SimRejectionReason, ClientRejectionReason>();
    }

    [Fact]
    public void ComponentIds_TheProjectionReads_AreTheDeclaredWireValues()
    {
        // Pinned on purpose: these are wire data and must never be renumbered, so a change here is a
        // protocol revision, not a refactor.
        Assert.Equal(1, SnapshotComponentId.Position);
        Assert.Equal(2, SnapshotComponentId.Movement);
        Assert.Equal(3, SnapshotComponentId.Vitals);
        Assert.Equal(4, SnapshotComponentId.Appearance);
        Assert.Equal(13, SnapshotComponentId.Inventory);

        Assert.True(SnapshotComponentId.IsKnown(SnapshotComponentId.Position));
        Assert.True(SnapshotComponentId.IsKnown(SnapshotComponentId.Movement));
        Assert.True(SnapshotComponentId.IsKnown(SnapshotComponentId.Vitals));
        Assert.True(SnapshotComponentId.IsKnown(SnapshotComponentId.Appearance));
        Assert.True(SnapshotComponentId.IsKnown(SnapshotComponentId.Inventory));
    }

    [Fact]
    public void Reader_DecodesMovementUnderTheDeclaredComponentId()
    {
        byte[] components = SnapshotFactory.Set(
            (SnapshotComponentId.Movement, SnapshotFactory.Movement(1536, 512, CryBits.Core.Math.Direction.Right, moving: true)));

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(components);

        Assert.NotNull(set.Movement);
        Assert.Equal(new CryBits.Core.Math.WorldPosition(1536, 512), set.Movement!.Value.Target);
        Assert.Equal(CryBits.Core.Math.Direction.Right, set.Movement.Value.Direction);
        Assert.Equal(MovementPace.Walk, set.Movement.Value.Pace);
        Assert.True(set.Movement.Value.Moving);
    }

    [Fact]
    public void Reader_DecodesTheMovementBodyGoldenVector()
    {
        // W7-F owns the canonical Movement body (protocol id 2); this vector pins the provisional layout
        // the client projection reads: i32 targetX, i32 targetY, u8 direction, u8 pace, u8 moving. The
        // bytes are written by hand so a silent layout drift fails here instead of at runtime.
        byte[] body =
        [
            0x00, 0x06, 0x00, 0x00, // targetX = 1536
            0x00, 0x02, 0x00, 0x00, // targetY = 512
            0x02,                   // Direction.Right
            0x01,                   // MovementPace.Run
            0x01,                   // moving
        ];

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Movement, body)));

        Assert.NotNull(set.Movement);
        Assert.Equal(new CryBits.Core.Math.WorldPosition(1536, 512), set.Movement!.Value.Target);
        Assert.Equal(CryBits.Core.Math.Direction.Right, set.Movement.Value.Direction);
        Assert.Equal(MovementPace.Run, set.Movement.Value.Pace);
        Assert.True(set.Movement.Value.Moving);
    }

    [Fact]
    public void Reader_DropsAMalformedMovementBody()
    {
        byte[] components = SnapshotFactory.Set(
            (SnapshotComponentId.Movement, [0x01, 0x02, 0x03]));

        ReplicaComponentSet set = ReplicaComponentBodyReader.Default.Read(components);

        Assert.Null(set.Movement);
        Assert.True(set.IsEmpty);
    }

    private static void AssertNumericParity<TContract, TEvent>()
        where TContract : struct, Enum
        where TEvent : struct, Enum
    {
        TContract[] contract = Enum.GetValues<TContract>();
        TEvent[] mirrored = Enum.GetValues<TEvent>();

        Assert.Equal(contract.Length, mirrored.Length);

        foreach (TContract value in contract)
        {
            int numeric = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
            var copy = (TEvent)Enum.ToObject(typeof(TEvent), numeric);

            Assert.True(Enum.IsDefined(copy), $"{typeof(TEvent).Name} is missing {value} ({numeric}).");
            Assert.Equal(value.ToString(), copy.ToString());
            Assert.Equal(numeric, Convert.ToInt32(copy, System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
