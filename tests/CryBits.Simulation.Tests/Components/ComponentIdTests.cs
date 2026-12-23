using CryBits.Contracts.Components;

namespace CryBits.Simulation.Tests.Components;

/// <summary>Verifies that component identities are stable, distinct, and never renumbered.</summary>
public sealed class ComponentIdTests
{
    /// <summary>Every identity keeps the exact value that was assigned to it.</summary>
    [Fact]
    public void Identities_keep_their_assigned_values()
    {
        Assert.Equal(1, ComponentId.Position);
        Assert.Equal(2, ComponentId.Movement);
        Assert.Equal(3, ComponentId.Vitals);
        Assert.Equal(4, ComponentId.Appearance);
        Assert.Equal(5, ComponentId.PlayerProfile);
        Assert.Equal(6, ComponentId.NpcState);
        Assert.Equal(7, ComponentId.PathFollow);
        Assert.Equal(8, ComponentId.Aggro);
        Assert.Equal(9, ComponentId.Combat);
        Assert.Equal(10, ComponentId.Progression);
        Assert.Equal(11, ComponentId.Spawn);
        Assert.Equal(12, ComponentId.ZoneTransfer);
        Assert.Equal(13, ComponentId.Inventory);
        Assert.Equal(14, ComponentId.Equipment);
        Assert.Equal(15, ComponentId.Hotbar);
        Assert.Equal(16, ComponentId.ShopSession);
        Assert.Equal(17, ComponentId.GroundItem);
        Assert.Equal(18, ComponentId.DialogueSession);
        Assert.Equal(19, ComponentId.QuestLog);
        Assert.Equal(20, ComponentId.CustomVitals);
        Assert.Equal(21, ComponentId.MapAreaContact);
    }

    /// <summary>No two identities share a value and none of them is the reserved zero.</summary>
    [Fact]
    public void Identities_are_unique_and_non_zero()
    {
        ushort[] identities =
        [
            ComponentId.Position,
            ComponentId.Movement,
            ComponentId.Vitals,
            ComponentId.Appearance,
            ComponentId.PlayerProfile,
            ComponentId.NpcState,
            ComponentId.PathFollow,
            ComponentId.Aggro,
            ComponentId.Combat,
            ComponentId.Progression,
            ComponentId.Spawn,
            ComponentId.ZoneTransfer,
            ComponentId.Inventory,
            ComponentId.Equipment,
            ComponentId.Hotbar,
            ComponentId.ShopSession,
            ComponentId.GroundItem,
            ComponentId.DialogueSession,
            ComponentId.QuestLog,
            ComponentId.CustomVitals,
            ComponentId.MapAreaContact,
        ];

        Assert.Equal(identities.Length, identities.Distinct().Count());
        Assert.DoesNotContain((ushort)0, identities);
    }

    /// <summary>Component flags compose as independent bits.</summary>
    [Fact]
    public void Flags_compose_as_bits()
    {
        Assert.Equal(0, (int)ComponentFlags.None);

        var combined = ComponentFlags.Replicated | ComponentFlags.Persistent;

        Assert.True(combined.HasFlag(ComponentFlags.Replicated));
        Assert.True(combined.HasFlag(ComponentFlags.Persistent));
        Assert.False(combined.HasFlag(ComponentFlags.ServerOnly));
        Assert.NotEqual(0, (int)ComponentFlags.Replicated);
        Assert.NotEqual((int)ComponentFlags.Replicated, (int)ComponentFlags.ServerOnly);
        Assert.NotEqual((int)ComponentFlags.ServerOnly, (int)ComponentFlags.Persistent);
    }
}
