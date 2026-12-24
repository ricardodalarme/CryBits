using System.Buffers.Binary;
using CryBits.Client.Replication;
using CryBits.Networking.Snapshots;

namespace CryBits.Client.Tests.Replication;

public sealed class ComponentBodyTests
{
    [Fact]
    public void Appearance_body_carries_the_look_identity()
    {
        var sprite = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var look = Guid.Parse("77777777-7777-7777-7777-777777777777");

        var set = ReplicaComponentBodyReader.Default.Read(
            Entry(
                SnapshotComponentId.Appearance,
                SnapshotFactory.Appearance(sprite, 7, 1, 2, 3, look)));

        Assert.NotNull(set.Appearance);
        Assert.Equal(sprite, set.Appearance!.Value.Sprite.Value);
        Assert.Equal(7, set.Appearance.Value.Palette);
        Assert.Equal(1, set.Appearance.Value.Gender);
        Assert.Equal(2, set.Appearance.Value.Hair);
        Assert.Equal(3, set.Appearance.Value.Body);
        Assert.Equal(look, set.Appearance.Value.Look.Value);
        Assert.True(set.Appearance.Value.HasLook);
    }

    [Fact]
    public void Profile_and_progression_bodies_are_decoded()
    {
        var classId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        byte[] profile = [.. classId.ToByteArray(), 0, 3, .. "Ana"u8];
        var progression = new byte[164];
        BinaryPrimitives.WriteInt64LittleEndian(progression, 250);
        BinaryPrimitives.WriteInt32LittleEndian(progression.AsSpan(8), 2);
        BinaryPrimitives.WriteInt32LittleEndian(progression.AsSpan(12), 3);

        var set = ReplicaComponentBodyReader.Default.Read(
            [.. Entry(SnapshotComponentId.PlayerProfile, profile), .. Entry(SnapshotComponentId.Progression, progression)]);

        Assert.Equal("Ana", set.Profile?.Name);
        Assert.Equal(classId, set.Profile?.Class.Value);
        Assert.Equal(250, set.Progression?.Experience);
        Assert.Equal(2, set.Progression?.Level);
        Assert.Equal(3, set.Progression?.StatPoints);
    }

    [Fact]
    public void Inventory_delta_merges_changed_and_cleared_slots_onto_baseline()
    {
        var itemA = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition>(
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
        var itemB = new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition>(
            Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));
        var baselineSlots = Enumerable.Repeat(CryBits.Rendering.Views.InventorySlotView.Empty, 6).ToArray();
        baselineSlots[0] = new CryBits.Rendering.Views.InventorySlotView(itemA, 3);
        baselineSlots[2] = new CryBits.Rendering.Views.InventorySlotView(itemB, 1);
        var baseline = new CryBits.Rendering.Views.InventoryView([.. baselineSlots]);

        // Delta: marker (0xFFFF), count = 2, slot 0 -> itemA x7, slot 2 -> cleared.
        var body = new byte[4 + (2 + 1 + 16 + 4) + (2 + 1)];
        BinaryPrimitives.WriteUInt16LittleEndian(body, ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(4), 0);
        body[6] = 1;
        itemA.Value.TryWriteBytes(body.AsSpan(7, 16));
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(23), 7);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(27), 2);
        body[29] = 0;

        Assert.True(ReplicaComponentBodyReader.TryReadInventoryDelta(body, baseline, out var merged));
        Assert.Equal(6, merged.Slots.Length);
        Assert.Equal(itemA, merged.Slots[0].Item);
        Assert.Equal(7, merged.Slots[0].Amount);
        Assert.True(merged.Slots[2].IsEmpty);
    }

    private static byte[] Entry(ushort id, byte[] body)
    {
        var entry = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(entry, id);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(2), (ushort)body.Length);
        body.CopyTo(entry, 4);
        return entry;
    }
}
