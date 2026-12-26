using CryBits.Contracts.Components;

namespace CryBits.Simulation.Tests.Components;

/// <summary>Verifies that the hand-laid-out component identities are never renumbered.</summary>
public sealed class ComponentIdTests
{
    /// <summary>Every identity keeps the exact value that was assigned to it.</summary>
    [Fact]
    public void Identities_keep_their_assigned_values()
    {
        ushort[] identities =
        [
            ComponentId.Position,
            ComponentId.Movement,
            ComponentId.Appearance,
            ComponentId.Progression,
            ComponentId.Inventory,
            ComponentId.Equipment,
        ];

        Assert.Equal([1, 2, 3, 4, 5, 6], identities);
    }
}
