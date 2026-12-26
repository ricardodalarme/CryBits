using CryBits.Client.Replication;
using CryBits.Rendering.Views;
using CryBits.Networking.Snapshots;
using CryBits.Contracts.Movement;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// The presentation mirrors of wire data must stay numerically identical to their sources.
/// </summary>
/// <remarks>
/// Enums shared between the client and the contracts are declared once and used directly. The remaining
/// presentation-local mirrors are the ones deliberately named differently from their source enum; these
/// tests keep them honest.
/// </remarks>
public sealed class ProtocolParityTests
{
    [Fact]
    public void PresentationMovementPace_MirrorsTheSimulationMode()
    {
        MovementMode[] simulation = Enum.GetValues<MovementMode>();
        MovementPace[] mirrored = Enum.GetValues<MovementPace>();

        Assert.Equal(simulation.Length, mirrored.Length);

        foreach (MovementMode mode in simulation)
        {
            var copy = (MovementPace)(int)mode;

            Assert.True(Enum.IsDefined(copy), $"Presentation pace {mode} ({mode}) is missing.");
            Assert.Equal(mode.ToString(), copy.ToString());
            Assert.Equal((int)mode, (int)copy);
        }
    }

    [Fact]
    public void ComponentIds_TheProjectionReads_AreTheDeclaredWireValues()
    {
        // Pinned on purpose: these are wire data and must never be renumbered, so a change here is a
        // protocol revision, not a refactor.
        Assert.Equal(1, SnapshotComponentId.Position);
        Assert.Equal(2, SnapshotComponentId.Movement);
        Assert.Equal(3, SnapshotComponentId.Appearance);
        Assert.Equal(5, SnapshotComponentId.Inventory);
    }

    [Fact]
    public void Reader_DecodesMovementUnderTheDeclaredComponentId()
    {
        byte[] components = SnapshotFactory.Set(
            (SnapshotComponentId.Movement, SnapshotFactory.Movement(heading: 17, moving: true)));

        ReplicaComponentSet set = ReplicaComponentReader.Default.Read(components);

        Assert.True(set.Has<MovementState>());
        Assert.Equal(17, set.Find<MovementState>()!.Value.Heading);
        Assert.Equal(MovementMode.Walk, set.Find<MovementState>()!.Value.Mode);
        Assert.True(set.Find<MovementState>()!.Value.Moving);
    }

    [Fact]
    public void Reader_DecodesTheMovementBodyGoldenVector()
    {
        // u8 heading, u8 pace, u8 moving, written by hand so a silent layout drift fails here.
        byte[] body = [17, 0x01, 0x01];

        ReplicaComponentSet set = ReplicaComponentReader.Default.Read(
            SnapshotFactory.Set((SnapshotComponentId.Movement, body)));

        Assert.True(set.Has<MovementState>());
        Assert.Equal(17, set.Find<MovementState>()!.Value.Heading);
        Assert.Equal(MovementMode.Run, set.Find<MovementState>()!.Value.Mode);
        Assert.True(set.Find<MovementState>()!.Value.Moving);
    }

    [Fact]
    public void Reader_DropsAMalformedMovementBody()
    {
        byte[] components = SnapshotFactory.Set(
            (SnapshotComponentId.Movement, [0x01, 0x02]));

        ReplicaComponentSet set = ReplicaComponentReader.Default.Read(components);

        Assert.False(set.Has<MovementState>());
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
