using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Tests.Components;

/// <summary>
/// Verifies that the handle-bearing components test <see cref="EntityHandle.None"/> instead of a
/// default handle.
/// </summary>
public sealed class TargetSentinelTests
{
    /// <summary>
    /// A default handle is a valid entity slot, so only <see cref="EntityHandle.None"/> means "no
    /// target".
    /// </summary>
    [Fact]
    public void Default_handle_is_not_the_none_sentinel()
    {
        Assert.False(default(EntityHandle).IsNone);
        Assert.True(default(EntityHandle).Equals(new EntityHandle(0, 0)));
        Assert.True(EntityHandle.None.IsNone);
    }

    /// <summary><see cref="NpcState.HasTarget"/> recognizes only the explicit sentinel.</summary>
    [Fact]
    public void Npc_state_target_uses_the_explicit_sentinel()
    {
        var noTarget = new NpcState(default, EntityHandle.None, -1, 0);
        var targeted = new NpcState(default, new EntityHandle(0, 0), -1, 0);

        Assert.False(noTarget.HasTarget);
        Assert.True(targeted.HasTarget);

        // A default-constructed component carries the valid default handle, not the sentinel.
        Assert.True(default(NpcState).HasTarget);
    }

    /// <summary><see cref="Aggro.HasTarget"/> recognizes only the explicit sentinel.</summary>
    [Fact]
    public void Aggro_target_uses_the_explicit_sentinel()
    {
        var noTarget = new Aggro(EntityHandle.None, 0, 0);
        var targeted = new Aggro(new EntityHandle(0, 0), 10, 5);

        Assert.False(noTarget.HasTarget);
        Assert.True(targeted.HasTarget);
        Assert.True(default(Aggro).HasTarget);
    }

    /// <summary><see cref="AttackState.HasTarget"/> recognizes only the explicit sentinel.</summary>
    [Fact]
    public void Combat_target_uses_the_explicit_sentinel()
    {
        var noTarget = new AttackState(EntityHandle.None, 0, 4);
        var targeted = new AttackState(new EntityHandle(0, 0), 1, 4);

        Assert.False(noTarget.HasTarget);
        Assert.True(targeted.HasTarget);
        Assert.True(default(AttackState).HasTarget);
    }

    /// <summary>A real handle with a non-zero slot is a target.</summary>
    [Fact]
    public void A_real_handle_is_a_target()
    {
        var handle = new EntityHandle(7, 2);

        Assert.True(new NpcState(default, handle, 0, 0).HasTarget);
        Assert.True(new Aggro(handle, 1, 1).HasTarget);
        Assert.True(new AttackState(handle, 1, 1).HasTarget);
    }
}
