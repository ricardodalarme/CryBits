using CryBits.Contracts.Common;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;

namespace CryBits.Server.Tests.Replication;

/// <summary>Clients are never sent what only the server needs.</summary>
public sealed class ClientFormTests
{
    [Fact]
    public void An_npc_is_sent_without_its_target_and_timers()
    {
        var zone = ReplicationTestKit.NewZone(ReplicationTestKit.NewContent());
        EntityHandle player = ReplicationTestKit.NewPlayer(zone, 1, 1);
        EntityHandle npc = ReplicationTestKit.NewNpc(zone, 2, 2);
        using (var state = zone.World.Write<NpcState>(npc))
        {
            state.Value = state.Value with { Target = player, SpawnIndex = 7, RespawnTick = 1234 };
        }

        var changed = default(BitSet256);
        changed.Set(Number<NpcState>(zone));
        var result = ReplicationTestKit.Projection().ProjectUpdate(zone, npc, EntityKind.Npc, changed, isOwner: false);

        AssertSent(result.Components.Span, new NpcState(ReplicationTestKit.NpcId, EntityHandle.None, -1, 0));
    }

    [Fact]
    public void A_ground_item_is_sent_without_its_owner_and_expiry()
    {
        var zone = ReplicationTestKit.NewZone(ReplicationTestKit.NewContent());
        EntityHandle ground = ReplicationTestKit.NewGroundItem(zone, 2, 2);
        using (var item = zone.World.Write<GroundItem>(ground))
        {
            item.Value = item.Value with { DespawnTick = 900, Owner = EntityKey.New(), OwnedUntilTick = 500 };
        }

        var changed = default(BitSet256);
        changed.Set(Number<GroundItem>(zone));
        var result = ReplicationTestKit.Projection().ProjectUpdate(zone, ground, EntityKind.GroundItem, changed, isOwner: false);

        AssertSent(result.Components.Span, new GroundItem(ReplicationTestKit.ItemId, 2, 0));
    }

    private static byte Number<T>(CryBits.Simulation.Zones.ZoneState zone)
        where T : unmanaged =>
        (byte)zone.World.Components.All.Single(column => column.ComponentType == typeof(T)).Id;

    // One entry: a four-byte header, then the struct without its trailing zeros.
    private static void AssertSent<T>(ReadOnlySpan<byte> sent, T expected)
        where T : unmanaged =>
        Assert.Equal(
            Convert.ToHexString(System.Runtime.InteropServices.MemoryMarshal.AsBytes([expected]).TrimEnd((byte)0)),
            Convert.ToHexString(sent[4..]));
}
