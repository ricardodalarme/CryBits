using CryBits.Contracts.Components;

namespace CryBits.Simulation.Tests.Components;

/// <summary>Verifies that the components Contracts numbers keep the exact values assigned to them.</summary>
public sealed class ComponentIdTests
{
    /// <summary>Every identity keeps the exact value that was assigned to it.</summary>
    [Fact]
    public void Identities_keep_their_assigned_values()
    {
        ushort[] identities = [ComponentId.Position, ComponentId.Movement];

        Assert.Equal([1, 2], identities);
    }
}
