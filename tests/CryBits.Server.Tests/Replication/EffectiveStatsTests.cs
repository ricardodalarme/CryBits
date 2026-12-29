using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Tests.Integration;

namespace CryBits.Server.Tests.Replication;

/// <summary>The stats a player is sent are the ones the simulation fights with.</summary>
public sealed class EffectiveStatsTests
{
    [Fact]
    public void Progression_on_the_wire_adds_the_class_base_to_spent_points()
    {
        var zone = ReplicationTestKit.NewZone(OnlineServerHarness.BuildContent());
        var player = ReplicationTestKit.NewPlayer(zone, 1, 1);
        using (var profile = zone.World.Write<PlayerProfile>(player))
        {
            profile.Value = profile.Value with { Class = TestData.ClassId };
        }

        var changed = default(BitSet256);
        changed.Set(RpgShared.Model.Components.NumberOf<EquipmentState>());
        var result = ReplicationTestKit
            .Projection()
            .ProjectUpdate(zone, player, EntityKind.Player, changed, isOwner: true);

        // New equipment resends progression too: 2 strength spent on a base of 2.
        Assert.True(result.Written.Has(RpgShared.Model.Components.NumberOf<ProgressionState>()));
        var writer = new SnapshotComponentSetWriter();
        writer.Write(new ProgressionState(120, 3, 1, 4, 6, 8, 10, 12));
        writer.Write(zone.World.Read<EquipmentState>(player));
        Assert.Equal(writer.ToMemory().ToArray(), result.Components.ToArray());
    }
}
