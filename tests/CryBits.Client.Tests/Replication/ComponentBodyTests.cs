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

    private static byte[] Entry(ushort id, byte[] body)
    {
        var entry = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(entry, id);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(2), (ushort)body.Length);
        body.CopyTo(entry, 4);
        return entry;
    }
}
