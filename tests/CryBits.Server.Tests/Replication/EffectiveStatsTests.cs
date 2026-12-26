using CryBits.Gameplay.Shared.Characters;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using CryBits.Server.Tests.Integration;

namespace CryBits.Server.Tests.Replication;

/// <summary>The stats a player is sent are the ones the simulation fights with.</summary>
public sealed class EffectiveStatsTests
{
    [Fact]
    public void Progression_on_the_wire_adds_the_class_base_to_spent_points()
    {
        var zone = ReplicationTestKit.NewZone(OnlineServerHarness.BuildContent());
        EntityHandle player = ReplicationTestKit.NewPlayer(zone, 1, 1);
        using (var profile = zone.World.Write<PlayerProfile>(player))
        {
            profile.Value = profile.Value with { Class = TestData.ClassId };
        }

        var changed = default(BitSet256);
        changed.Set(SnapshotComponentId.Equipment);
        ProjectionResult result = new SnapshotProjection().ProjectUpdate(zone, player, EntityKind.Player, changed, isOwner: true);

        // New equipment resends progression too: 2 strength spent on a base of 2.
        Assert.NotEqual(0ul, result.Mask & SnapshotComponentId.Mask(SnapshotComponentId.Progression));
        var writer = new SnapshotComponentSetWriter();
        writer.WriteProgression(new ProgressionState(120, 3, 1, 4, 6, 8, 10, 12));
        writer.WriteEquipment(zone.World.Read<EquipmentState>(player));
        Assert.Equal(writer.ToMemory().ToArray(), result.Components.ToArray());
    }
}
