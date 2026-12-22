using CryBits.Contracts.Modules;
using Xunit;

namespace CryBits.Contracts.Tests.Modules;

public readonly record struct SkillSave(int Level, long Experience);

public readonly record struct OptionalSave(int Level);

public sealed class ModuleDataTests
{
    [Fact]
    public void Components_round_trip_as_json()
    {
        var sent = new SkillSave(3, 12345678901);

        var bytes = ModuleData.Write(sent);

        Assert.True(ModuleData.TryRead<SkillSave>(bytes, out var received));
        Assert.Equal(sent, received);
    }

    [Fact]
    public void A_missing_field_reads_as_its_default()
    {
        Assert.True(ModuleData.TryRead<OptionalSave>("{}"u8, out var received));
        Assert.Equal(new OptionalSave(0), received);
    }

    [Fact]
    public void Malformed_json_is_refused()
    {
        Assert.False(ModuleData.TryRead<SkillSave>("not json"u8, out var value));
        Assert.Equal(default, value);
        Assert.False(ModuleData.TryRead<SkillSave>("{\"level\":\"high\"}"u8, out _));
        Assert.False(ModuleData.TryRead<SkillSave>("{\"level\":"u8, out _));
        Assert.False(ModuleData.TryRead<SkillSave>("[]"u8, out _));
    }
}
