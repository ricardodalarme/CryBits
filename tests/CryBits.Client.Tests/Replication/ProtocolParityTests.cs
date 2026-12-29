using CryBits.Client.Replication;
using CryBits.Contracts.Components;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Rendering.Views;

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
        var simulation = Enum.GetValues<MovementMode>();
        var mirrored = Enum.GetValues<MovementPace>();

        Assert.Equal(simulation.Length, mirrored.Length);

        foreach (var mode in simulation)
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
        Assert.Equal(1, ComponentId.Position);
        Assert.Equal(2, ComponentId.Movement);
        Assert.Equal(3, RpgShared.Model.Components.NumberOf<Appearance>());
        Assert.Equal(5, RpgShared.Model.Components.NumberOf<InventoryState>());
    }

    [Fact]
    public void Reader_DecodesMovementUnderTheDeclaredComponentId()
    {
        var components = SnapshotFactory.Set(
            (ComponentId.Movement, SnapshotFactory.Movement(heading: 17, moving: true))
        );

        var set = ReplicaComponentReader.Default.Read(components);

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

        var set = ReplicaComponentReader.Default.Read(SnapshotFactory.Set((ComponentId.Movement, body)));

        Assert.True(set.Has<MovementState>());
        Assert.Equal(17, set.Find<MovementState>()!.Value.Heading);
        Assert.Equal(MovementMode.Run, set.Find<MovementState>()!.Value.Mode);
        Assert.True(set.Find<MovementState>()!.Value.Moving);
    }

    [Fact]
    public void Reader_DropsAMalformedMovementBody()
    {
        var components = SnapshotFactory.Set((ComponentId.Movement, [0x01, 0x02]));

        var set = ReplicaComponentReader.Default.Read(components);

        Assert.False(set.Has<MovementState>());
        Assert.True(set.IsEmpty);
    }
}
