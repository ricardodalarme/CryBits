using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using Mining.Shared;

namespace CryBits.Contracts.Tests.Modules;

public enum Tone : byte
{
    Quiet,
    Loud,
}

[Flags]
public enum Marks
{
    None = 0,
    Star = 1,
    Pin = 2,
}

[InlineArray(3)]
public struct Three
{
    private int _value;
}

public readonly record struct Line(string Text, ContentId<OreDefinition> Ore);

[Message("mygame.everything")]
public readonly partial record struct Everything(
    bool Flag,
    sbyte Small,
    ushort Port,
    char Letter,
    long Big,
    ulong Huge,
    Guid Id,
    Tone Tone,
    Marks Marks,
    int? Maybe,
    EntityHandle Who,
    Three Numbers,
    ImmutableArray<Line> Lines
)
{
    public int Extra { get; init; }

    public bool IsBig => Big > 100;
}

public sealed partial class WireContractTests
{
    private static Everything Sample()
    {
        var numbers = default(Three);
        numbers[0] = 1;
        numbers[2] = -3;
        return new Everything(
            true,
            -2,
            7777,
            'ç',
            long.MinValue,
            ulong.MaxValue,
            new Guid("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b"),
            Tone.Loud,
            Marks.Star | Marks.Pin,
            9,
            new EntityHandle(4, 2),
            numbers,
            [new Line("olá", new ContentId<OreDefinition>(Guid.AllBitsSet)), new Line("", default)]
        )
        {
            Extra = 5,
        };
    }

    [Fact]
    public void Every_supported_field_comes_back()
    {
        var sent = Sample();
        var bytes = WireContract.ToBytes(sent);

        Assert.True(WireContract.TryRead<Everything>(bytes, out var received));
        Assert.Equal(bytes, WireContract.ToBytes(received));
        Assert.Equal(
            (sent.Big, sent.Huge, sent.Maybe, sent.Who, sent.Extra, sent.Marks),
            (received.Big, received.Huge, received.Maybe, received.Who, received.Extra, received.Marks)
        );
        Assert.Equal(sent.Lines, received.Lines);
        Assert.Equal(-3, received.Numbers[2]);
    }

    [Fact]
    public void Cut_short_or_longer_bytes_are_refused()
    {
        var bytes = WireContract.ToBytes(Sample());

        for (var length = 0; length < bytes.Length; length++)
        {
            Assert.False(WireContract.TryRead<Everything>(bytes.AsSpan(0, length), out _));
        }

        Assert.False(WireContract.TryRead<Everything>([.. bytes, 0], out _));
    }

    [Fact]
    public void Random_bytes_never_throw()
    {
        var random = new Random(7);
        var valid = WireContract.ToBytes(Sample());
        for (var i = 0; i < 20_000; i++)
        {
            var noise = new byte[random.Next(200)];
            random.NextBytes(noise);
            _ = WireContract.TryRead<Everything>(noise, out _);

            var damaged = valid.ToArray();
            damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            _ = WireContract.TryRead<Everything>(damaged, out _);
        }
    }

    [Message("mygame.tone")]
    private readonly partial record struct Toned(Tone Tone, Marks Marks);

    [Fact]
    public void Values_an_enum_does_not_name_are_refused()
    {
        Assert.True(WireContract.TryRead<Toned>([1, 3, 0, 0, 0], out _));
        Assert.False(WireContract.TryRead<Toned>([2, 0, 0, 0, 0], out _));
        Assert.False(WireContract.TryRead<Toned>([0, 4, 0, 0, 0], out _));
    }

    [Message("mygame.positive")]
    private readonly partial record struct Positive
    {
        public Positive(int amount)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(amount);
            Amount = amount;
        }

        public int Amount { get; }
    }

    [Fact]
    public void Values_a_constructor_refuses_are_not_read()
    {
        Assert.True(WireContract.TryRead<Positive>([1, 0, 0, 0], out var good));
        Assert.Equal(1, good.Amount);
        Assert.False(WireContract.TryRead<Positive>([255, 255, 255, 255], out _));
    }

    [Message("mygame.card")]
    private readonly partial record struct Card(EntityHandle Who, int Value);

    [Message("mygame.carried")]
    private readonly partial record struct Carried(bool Flag, EntityHandle Who);

    [Fact]
    public void Entities_are_translated_both_ways()
    {
        var sent = new Card(new EntityHandle(2, 7), 5);
        var bytes = WireContract.ToBytes(sent, h => new EntityHandle(h.Index + 100, h.Generation + 1));

        Assert.True(
            WireContract.TryRead<Card>(bytes, h => new EntityHandle(h.Index - 100, h.Generation - 1), out var received)
        );

        Assert.Equal(sent, received);
        Assert.True(WireContract.TryRead<Card>(bytes, out var untranslated));
        Assert.Equal(new EntityHandle(102, 8), untranslated.Who);
    }

    [Fact]
    public void Cut_short_entity_bytes_do_not_call_the_translator()
    {
        var bytes = WireContract.ToBytes(new Carried(true, new EntityHandle(3, 4)));

        for (var length = 0; length < bytes.Length; length++)
        {
            var calls = 0;
            EntityHandle Count(EntityHandle handle)
            {
                calls++;
                return handle;
            }

            Assert.False(WireContract.TryRead<Carried>(bytes.AsSpan(0, length), Count, out _));
            Assert.Equal(0, calls);
        }

        Assert.False(WireContract.TryRead<Carried>([.. bytes, 0], out _));
    }

    [Fact]
    public void Truncation_after_an_entity_calls_the_translator_once()
    {
        var bytes = WireContract.ToBytes(new Card(new EntityHandle(2, 7), 5));

        for (var length = 8; length < bytes.Length; length++)
        {
            var calls = 0;
            EntityHandle Count(EntityHandle handle)
            {
                calls++;
                return handle;
            }

            Assert.False(WireContract.TryRead<Card>(bytes.AsSpan(0, length), Count, out _));
            Assert.Equal(1, calls);
        }
    }

    [Fact]
    public void Trailing_bytes_after_an_entity_call_the_translator_once()
    {
        var bytes = WireContract.ToBytes(new Card(new EntityHandle(2, 7), 5));
        var calls = 0;
        EntityHandle Count(EntityHandle handle)
        {
            calls++;
            return handle;
        }

        Assert.False(WireContract.TryRead<Card>([.. bytes, 0], Count, out _));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Impossible_bytes_before_an_entity_do_not_call_the_translator()
    {
        var calls = 0;
        EntityHandle Count(EntityHandle handle)
        {
            calls++;
            return handle;
        }

        Assert.False(WireContract.TryRead<Carried>([2, 0, 0, 0, 0, 0, 0, 0, 0], Count, out _));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void A_command_is_its_fields_and_nothing_else() =>
        Assert.Equal(8, WireContract.ToBytes(new Mine(new EntityHandle(1, 2))).Length);
}
