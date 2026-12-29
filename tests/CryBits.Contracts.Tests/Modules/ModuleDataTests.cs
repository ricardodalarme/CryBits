using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Contracts.Tests.Modules;

public readonly record struct SkillSave(int Level, long Experience);

public readonly record struct OptionalSave(int Level);

public sealed class ModuleDataTests
{
    private readonly ModuleData _data = new();

    [Fact]
    public void Spells_are_saved_as_the_ticks_left_and_come_back_on_the_loading_clock()
    {
        var spell = new ContentId<SpellDefinition>(Guid.Parse("e2201000-0000-4000-8000-000000000001"));
        var ready = new ContentId<SpellDefinition>(Guid.Parse("e2201000-0000-4000-8000-000000000002"));
        Assert.True(Spellbook.Empty.TryLearn(spell, out var book));
        Assert.True(book.TryLearn(ready, out book));
        book = book.WithSlot(0, new SpellSlot(spell, new Tick(1045))).WithSlot(1, new SpellSlot(ready, new Tick(900)));

        var bytes = _data.Write(book, new Tick(1000));

        Assert.Contains("\"slots\":[", System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.True(_data.TryRead<Spellbook>(bytes, new Tick(20), out var loaded));
        Assert.Equal([new SpellSlot(spell, new Tick(65)), new SpellSlot(ready, Tick.Zero)], loaded.Known);
    }

    [Fact]
    public void A_list_longer_than_the_component_holds_is_refused()
    {
        var json = "{\"slots\":[" + string.Join(',', Enumerable.Repeat("{}", Spellbook.Capacity + 1)) + "]}";

        Assert.False(_data.TryRead<Spellbook>(System.Text.Encoding.UTF8.GetBytes(json), Tick.Zero, out _));
    }

    [Fact]
    public void Components_round_trip_as_json()
    {
        var sent = new SkillSave(3, 12345678901);

        var bytes = _data.Write(sent, Tick.Zero);

        Assert.True(_data.TryRead<SkillSave>(bytes, Tick.Zero, out var received));
        Assert.Equal(sent, received);
    }

    [Fact]
    public void A_missing_field_reads_as_its_default()
    {
        Assert.True(_data.TryRead<OptionalSave>("{}"u8, Tick.Zero, out var received));
        Assert.Equal(new OptionalSave(0), received);
    }

    [Fact]
    public void Malformed_json_is_refused()
    {
        Assert.False(_data.TryRead<SkillSave>("not json"u8, Tick.Zero, out var value));
        Assert.Equal(default, value);
        Assert.False(
            _data.TryRead<SkillSave>( /*lang=json,strict*/
                "{\"level\":\"high\"}"u8,
                Tick.Zero,
                out _
            )
        );
        Assert.False(_data.TryRead<SkillSave>("{\"level\":"u8, Tick.Zero, out _));
        Assert.False(_data.TryRead<SkillSave>("[]"u8, Tick.Zero, out _));
    }
}
