using System.Buffers.Binary;
using System.Text;
using CryBits.Core.Hashing;

namespace CryBits.Core.Tests.Hashing;

// The expected values in this file are a permanent replay contract. They pin the exact state
// fingerprint that desync detection and stored replays depend on. Never regenerate them to make a
// change pass: if one fails, the hasher changed and the existing fingerprints must be migrated.
public sealed class StateHasherTests
{
    private static ulong HashBytes(params byte[] data)
    {
        var hasher = new StateHasher();
        hasher.Append(data);
        return hasher.Value;
    }

    [Fact]
    public void Value_ForEmptyHasher_IsStableAndNonZero()
    {
        var first = new StateHasher();
        var second = new StateHasher();

        Assert.Equal(0x48218226FF3CD4BFUL, first.Value);
        Assert.Equal(first.Value, second.Value);
        Assert.NotEqual(0UL, first.Value);
    }

    [Fact]
    public void Append_Byte_MatchesGoldenValue()
    {
        Assert.Equal(0x19438AE6B813B33DUL, HashBytes(0x01));
    }

    [Fact]
    public void Append_Bytes_MatchesGoldenValue()
    {
        Assert.Equal(0x135C042ED46D0353UL, HashBytes(0x01, 0x02, 0x03));
    }

    [Fact]
    public void Append_LongMatchesGoldenValue()
    {
        var hasher = new StateHasher();
        hasher.Append(-1L);

        Assert.Equal(0xF4C5F3A54E47F82BUL, hasher.Value);
    }

    [Fact]
    public void Append_StringMatchesGoldenValue()
    {
        var hasher = new StateHasher();
        hasher.Append("abc");

        Assert.Equal(0xB9C4BE1EADD2D38BUL, hasher.Value);
    }

    [Fact]
    public void Append_UInt64MatchesGoldenValue()
    {
        var hasher = new StateHasher();
        hasher.Append(0x0102030405060708UL);

        Assert.Equal(0x825381F3E682BA49UL, hasher.Value);
    }

    [Fact]
    public void Append_LongSequenceMatchesGoldenValue()
    {
        var hasher = new StateHasher();
        hasher.Append("hello world");

        Assert.Equal(0x3F9957903C0FA255UL, hasher.Value);
    }

    [Fact]
    public void Append_ManyBytesMatchesGoldenValue()
    {
        var data = new byte[64];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)i;
        }

        Assert.Equal(0xBB88476E4ABD9198UL, HashBytes(data));
    }

    [Fact]
    public void Append_IsIndependentOfAppendGrouping()
    {
        var single = new StateHasher();
        single.Append([1, 2, 3, 4, 5, 6, 7, 8, 9]);

        var split = new StateHasher();
        split.Append((byte)1);
        split.Append([2, 3]);
        split.Append((byte)4);
        split.Append([5, 6, 7, 8, 9]);

        var emptyInterleaved = new StateHasher();
        emptyInterleaved.Append((byte)1);
        emptyInterleaved.Append([]);
        emptyInterleaved.Append([2, 3, 4, 5, 6, 7, 8, 9]);

        Assert.Equal(single.Value, split.Value);
        Assert.Equal(single.Value, emptyInterleaved.Value);
    }

    [Fact]
    public void Append_IntegerEqualsItsLittleEndianBytes()
    {
        var integer = new StateHasher();
        integer.Append(0x01020304u);

        Span<byte> expectedBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(expectedBytes, 0x01020304u);

        var bytes = new StateHasher();
        bytes.Append(expectedBytes);

        Assert.Equal(bytes.Value, integer.Value);
    }

    [Fact]
    public void Append_AllIntegerWidthsAgreeWithTheirBytes()
    {
        var hasher = new StateHasher();
        hasher.Append((ushort)0x0102);
        hasher.Append(0x03040506);
        hasher.Append(0x0708090A0B0C0D0EUL);

        byte[] expected =
        [
            0x02, 0x01,
            0x06, 0x05, 0x04, 0x03,
            0x0E, 0x0D, 0x0C, 0x0B, 0x0A, 0x09, 0x08, 0x07,
        ];

        Assert.Equal(HashBytes(expected), hasher.Value);
    }

    [Fact]
    public void Append_StringEqualsItsUtf8Bytes()
    {
        const string Text = "héllo, 世界 🎮";

        var textHasher = new StateHasher();
        textHasher.Append(Text);

        Assert.Equal(HashBytes(Encoding.UTF8.GetBytes(Text)), textHasher.Value);
    }

    [Fact]
    public void Append_EmptyStringOrBytesChangesNothing()
    {
        var baseline = new StateHasher();

        var appended = new StateHasher();
        appended.Append(string.Empty);
        appended.Append([]);

        Assert.Equal(baseline.Value, appended.Value);
    }

    [Fact]
    public void Append_IsOrderSensitive()
    {
        var forward = new StateHasher();
        forward.Append((byte)1);
        forward.Append((byte)2);

        var reversed = new StateHasher();
        reversed.Append((byte)2);
        reversed.Append((byte)1);

        Assert.NotEqual(forward.Value, reversed.Value);
    }

    [Fact]
    public void Append_IsValueSensitive()
    {
        var first = new StateHasher();
        first.Append(1UL);
        first.Append(2UL);
        first.Append(3UL);

        var second = new StateHasher();
        second.Append(1UL);
        second.Append(2UL);
        second.Append(4UL);

        Assert.NotEqual(first.Value, second.Value);
    }

    [Fact]
    public void Append_DistinguishesAppendingNothingFromAppendingZero()
    {
        var empty = new StateHasher();

        var zeroByte = new StateHasher();
        zeroByte.Append((byte)0);

        Assert.NotEqual(empty.Value, zeroByte.Value);
    }

    [Fact]
    public void Append_DistinguishesPaddingFromTheSameBytes()
    {
        var one = new StateHasher();
        one.Append((byte)1);

        var oneThenZero = new StateHasher();
        oneThenZero.Append((byte)1);
        oneThenZero.Append((byte)0);

        Assert.NotEqual(one.Value, oneThenZero.Value);
    }

    [Fact]
    public void Append_RejectsNullString()
    {
        var hasher = new StateHasher();

        Assert.Throws<ArgumentNullException>(() => hasher.Append((string)null!));
    }

    [Fact]
    public void Append_RawStringsAreAmbiguousWithoutFraming()
    {
        var split = new StateHasher();
        split.Append("ab");
        split.Append("c");

        var other = new StateHasher();
        other.Append("a");
        other.Append("bc");

        // Locked behavior: the raw overload appends UTF-8 bytes with no length or delimiter, so
        // field boundaries are invisible. Callers that hash variable-length fields must frame them.
        Assert.Equal(split.Value, other.Value);
    }

    [Fact]
    public void AppendLengthPrefixed_DistinguishesFieldBoundaries()
    {
        var split = new StateHasher();
        split.AppendLengthPrefixed("ab");
        split.AppendLengthPrefixed("c");

        var other = new StateHasher();
        other.AppendLengthPrefixed("a");
        other.AppendLengthPrefixed("bc");

        Assert.NotEqual(split.Value, other.Value);
    }

    [Fact]
    public void AppendLengthPrefixed_EqualsTheLengthWordThenTheUtf8Bytes()
    {
        const string Text = "héllo, 世界 🎮";
        var bytes = Encoding.UTF8.GetBytes(Text);

        var framed = new StateHasher();
        framed.AppendLengthPrefixed(Text);

        var expected = new StateHasher();
        expected.Append((uint)bytes.Length);
        expected.Append(bytes);

        Assert.Equal(expected.Value, framed.Value);
    }

    [Fact]
    public void AppendLengthPrefixed_HandlesStringsLongerThanTheStackBuffer()
    {
        var text = new string('x', 1000);
        var bytes = Encoding.UTF8.GetBytes(text);

        var framed = new StateHasher();
        framed.AppendLengthPrefixed(text);

        var expected = new StateHasher();
        expected.Append((uint)bytes.Length);
        expected.Append(bytes);

        Assert.Equal(expected.Value, framed.Value);
    }

    [Fact]
    public void AppendLengthPrefixed_EmptyStringAppendsAZeroLength()
    {
        var nothing = new StateHasher();
        var empty = new StateHasher();
        empty.AppendLengthPrefixed(string.Empty);

        var zeroLength = new StateHasher();
        zeroLength.Append(0u);

        Assert.NotEqual(nothing.Value, empty.Value);
        Assert.Equal(zeroLength.Value, empty.Value);
    }

    [Fact]
    public void AppendLengthPrefixed_RejectsNull()
    {
        var hasher = new StateHasher();

        Assert.Throws<ArgumentNullException>(() => hasher.AppendLengthPrefixed(null!));
    }

    [Fact]
    public void AppendTag_AppendsTheLittleEndianTagBytes()
    {
        var tagged = new StateHasher();
        tagged.AppendTag(0x01020304u);

        Assert.Equal(HashBytes(0x04, 0x03, 0x02, 0x01), tagged.Value);
    }

    [Fact]
    public void AppendTag_SeparatesIdenticalFieldSequences()
    {
        var loot = new StateHasher();
        loot.AppendTag(1u);
        loot.Append(7UL);

        var ai = new StateHasher();
        ai.AppendTag(2u);
        ai.Append(7UL);

        Assert.NotEqual(loot.Value, ai.Value);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Append_PartialWordTail_IsGroupingInvariant(int split)
    {
        byte[] data = [1, 2, 3, 4, 5, 6, 7, 8];

        var oneShot = new StateHasher();
        oneShot.Append(data);

        var splitHasher = new StateHasher();
        splitHasher.Append(data.AsSpan(0, split));
        var partial = splitHasher.Value;
        splitHasher.Append(data.AsSpan(split));

        Assert.Equal(oneShot.Value, splitHasher.Value);
        Assert.NotEqual(partial, splitHasher.Value);
    }

    [Fact]
    public void Append_EveryPrefixLengthHasDistinctValue()
    {
        // Covers the 1..7 pending-byte tails and the aligned words: a tail must never collide with a
        // shorter tail, a full word, or the empty hasher.
        var seen = new HashSet<ulong>();
        var hasher = new StateHasher();

        Assert.True(seen.Add(hasher.Value));
        for (var i = 1; i <= 16; i++)
        {
            hasher.Append((byte)i);

            Assert.True(seen.Add(hasher.Value), $"Prefix length {i} collided with an earlier prefix.");
        }
    }

    [Fact]
    public void Value_DoesNotConsumeTheHasher()
    {
        var hasher = new StateHasher();
        hasher.Append(0x1234UL);
        var before = hasher.Value;

        Assert.Equal(before, hasher.Value);

        hasher.Append(0x5678UL);

        Assert.NotEqual(before, hasher.Value);
    }

    [Fact]
    public void Reset_ReturnsToTheInitialState()
    {
        var fresh = new StateHasher();
        var hasher = new StateHasher();
        hasher.Append("some state that must be discarded");
        hasher.Append(123456789L);

        Assert.NotEqual(fresh.Value, hasher.Value);

        hasher.Reset();

        Assert.Equal(fresh.Value, hasher.Value);

        hasher.Append([1, 2, 3]);
        fresh.Append([1, 2, 3]);

        Assert.Equal(fresh.Value, hasher.Value);
    }

    [Fact]
    public void LongStrings_AreHashedWithoutTruncation()
    {
        var text = new string('x', 1000);

        var stringHasher = new StateHasher();
        stringHasher.Append(text);

        Assert.Equal(HashBytes(Encoding.UTF8.GetBytes(text)), stringHasher.Value);
    }
}
