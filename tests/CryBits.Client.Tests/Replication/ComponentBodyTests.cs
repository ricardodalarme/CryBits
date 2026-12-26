using System.Buffers.Binary;
using CryBits.Client.Replication;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Networking.Snapshots;

namespace CryBits.Client.Tests.Replication;

public sealed class ComponentBodyTests
{
    private static readonly CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition> ItemA =
        new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

    private static readonly CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition> ItemB =
        new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));

    [Fact]
    public void Appearance_body_carries_the_look_identity()
    {
        var sprite = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var look = Guid.Parse("77777777-7777-7777-7777-777777777777");

        var set = ReplicaComponentReader.Default.Read(
            Entry(
                SnapshotComponentId.Appearance,
                SnapshotFactory.Appearance(sprite, 7, 1, 2, 3, look)));

        Appearance appearance = Assert.NotNull(set.Find<Appearance>());
        Assert.Equal(sprite, appearance.Sprite.Value);
        Assert.Equal(7, appearance.Palette);
        Assert.Equal(1, appearance.Gender);
        Assert.Equal(2, appearance.Hair);
        Assert.Equal(3, appearance.Body);
        Assert.Equal(look, appearance.Look.Value);
    }

    [Fact]
    public void PlayerProfile_and_progression_bodies_are_decoded()
    {
        var classId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var profile = new CryBits.Gameplay.Shared.Characters.PlayerProfile(
            CryBits.Core.Collections.FixedString64.From("Ana"), new(classId), 0);
        var progression = new byte[164];
        BinaryPrimitives.WriteInt64LittleEndian(progression, 250);
        BinaryPrimitives.WriteInt32LittleEndian(progression.AsSpan(8), 2);
        BinaryPrimitives.WriteInt32LittleEndian(progression.AsSpan(12), 3);

        var set = ReplicaComponentReader.Default.Read(
            [.. Entry(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.PlayerProfile>(), CryBits.Contracts.Modules.ComponentBytes.Of(in profile).ToArray()), .. Entry(SnapshotComponentId.Progression, progression)]);

        Assert.Equal(profile, set.Find<CryBits.Gameplay.Shared.Characters.PlayerProfile>());
        ProgressionState read = Assert.NotNull(set.Find<ProgressionState>());
        Assert.Equal(250, read.Experience);
        Assert.Equal(2, read.Level);
        Assert.Equal(3, read.StatPoints);
    }

    [Fact]
    public void Inventory_delta_merges_changed_and_cleared_slots_onto_baseline()
    {
        InventoryState baseline = InventoryState.Empty
            .WithSlot(0, new ItemStack(ItemA, 3))
            .WithSlot(2, new ItemStack(ItemB, 1));

        // Changes, two of them: slot 0 holds item A x7, slot 2 is emptied.
        byte[] body = new byte[2 + (1 + 16 + 4) + 1];
        body[0] = 1;
        body[1] = 2;
        body[2] = 0;
        ItemA.Value.TryWriteBytes(body.AsSpan(3, 16));
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(19), 7);
        body[23] = 2 | 0x80;

        var set = ReplicaComponentReader.Default.Read(Entry(SnapshotComponentId.Inventory, body));
        var applied = (InventoryState)Assert.Single(set.Components).Over(baseline);

        Assert.Equal(ItemA, applied.GetSlot(0).Item);
        Assert.Equal(7, applied.GetSlot(0).Amount);
        Assert.True(applied.GetSlot(2).IsEmpty);
    }

    [Theory]
    [InlineData(new byte[] { 1, 255 })] // more changes than slots
    [InlineData(new byte[] { 1, 2, 0x81, 0x81 })] // one slot twice
    [InlineData(new byte[] { 1, 1, 64 | 0x80 })] // no such slot
    [InlineData(new byte[] { 1, 1 })] // truncated
    [InlineData(new byte[] { 1, 1, 0x80, 0 })] // padded
    [InlineData(new byte[] { 2, 0 })] // no such kind
    [InlineData(new byte[] { 0, 1 })] // a whole bag without its slot
    public void Inventory_rejects_hostile_bodies_and_keeps_the_bag(byte[] body)
    {
        InventoryState held = InventoryState.Empty.WithSlot(0, new ItemStack(ItemA, 3));
        InventoryState value = held;

        Assert.False(InventoryState.TryRead(body, ref value));
        Assert.Equal(held, value);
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
