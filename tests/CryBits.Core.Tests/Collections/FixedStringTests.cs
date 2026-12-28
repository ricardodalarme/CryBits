using System.Runtime.CompilerServices;
using System.Text;
using CryBits.Core.Collections;

namespace CryBits.Core.Tests.Collections;

public sealed class FixedStringTests
{
    [Fact]
    public void Capacities_AreTheDeclaredByteLimits()
    {
        Assert.Equal(32, FixedString32.Capacity);
        Assert.Equal(64, FixedString64.Capacity);
        Assert.Equal(256, FixedString256.Capacity);
    }

    [Fact]
    public void Ascii_RoundTrips()
    {
        var value = FixedString32.From("Player One");

        Assert.Equal(10, value.Length);
        Assert.False(value.IsEmpty);
        Assert.Equal("Player One", value.ToString());
        Assert.Equal(Encoding.UTF8.GetBytes("Player One"), value.AsSpan().ToArray());
    }

    [Fact]
    public void Unicode_RoundTripsWhenItFits()
    {
        const string Text = "héllo 世界 🎮";

        Assert.Equal(Text, FixedString64.From(Text).ToString());
        Assert.Equal(Text, FixedString256.From(Text).ToString());
    }

    [Fact]
    public void Empty_IsTheDefaultValue()
    {
        var empty = FixedString32.From(string.Empty);

        Assert.True(empty.IsEmpty);
        Assert.Equal(0, empty.Length);
        Assert.Equal(string.Empty, empty.ToString());
        Assert.Empty(empty.AsSpan().ToArray());
        Assert.Equal(default(FixedString32), empty);
    }

    [Fact]
    public void From_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => FixedString32.From(null!));
        Assert.Throws<ArgumentNullException>(() => FixedString64.From(null!));
        Assert.Throws<ArgumentNullException>(() => FixedString256.From(null!));
    }

    [Fact]
    public void ExactlyFullValues_AreNotTruncated()
    {
        var ascii32 = new string('a', FixedString32.Capacity);
        var ascii64 = new string('a', FixedString64.Capacity);
        var ascii256 = new string('a', FixedString256.Capacity);

        Assert.Equal(ascii32, FixedString32.From(ascii32).ToString());
        Assert.Equal(ascii64, FixedString64.From(ascii64).ToString());
        Assert.Equal(ascii256, FixedString256.From(ascii256).ToString());
    }

    [Fact]
    public void Ascii_TruncatesAtTheCapacity()
    {
        var value = FixedString32.From(new string('a', FixedString32.Capacity + 1));

        Assert.Equal(FixedString32.Capacity, value.Length);
        Assert.Equal(new string('a', FixedString32.Capacity), value.ToString());
    }

    [Fact]
    public void Multibyte_TruncationNeverSplitsASequence()
    {
        // 'é' is two UTF-8 bytes, so 32 bytes hold exactly 16 characters.
        var value = FixedString32.From(new string('é', 40));

        Assert.Equal(FixedString32.Capacity, value.Length);
        Assert.Equal(new string('é', 16), value.ToString());
        Assert.Equal(Encoding.UTF8.GetBytes(new string('é', 16)), value.AsSpan().ToArray());
    }

    [Fact]
    public void ThreeByte_TruncationStopsBeforeTheOverflowingCharacter()
    {
        // '界' is three UTF-8 bytes, so 32 bytes hold ten characters (30 bytes), not eleven (33).
        var value = FixedString32.From(new string('界', 20));

        Assert.Equal(30, value.Length);
        Assert.Equal(new string('界', 10), value.ToString());
        Assert.Equal(Encoding.UTF8.GetBytes(new string('界', 10)), value.AsSpan().ToArray());
    }

    [Fact]
    public void SurrogatePair_TruncationNeverSplitsTheEmoji()
    {
        // '🎮' is four UTF-8 bytes encoded as a UTF-16 surrogate pair.
        var value = FixedString32.From(string.Concat(Enumerable.Repeat("🎮", 20)));

        Assert.Equal(FixedString32.Capacity, value.Length);
        Assert.Equal(string.Concat(Enumerable.Repeat("🎮", 8)), value.ToString());
        Assert.Equal(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("🎮", 8))), value.AsSpan().ToArray());
    }

    [Fact]
    public void TruncatedValuesAlwaysDecodeToValidUtf8()
    {
        var sources = new[]
        {
            new string('é', 100),
            new string('界', 100),
            string.Concat(Enumerable.Repeat("🎮", 100)),
            string.Concat(Enumerable.Repeat("aé界🎮", 50)),
        };

        foreach (var source in sources)
        {
            AssertDecodesWithoutReplacement(FixedString32.From(source));
            AssertDecodesWithoutReplacement(FixedString64.From(source));
            AssertDecodesWithoutReplacement(FixedString256.From(source));
        }
    }

    [Fact]
    public void Truncation_StoresTheLongestCompleteRunePrefix()
    {
        string[] sources =
        [
            new string('a', 100),
            new string('é', 100),
            new string('界', 100),
            string.Concat(Enumerable.Repeat("🎮", 100)),
            string.Concat(Enumerable.Repeat("aé界🎮", 50)),
            "x" + new string('é', 100),
        ];

        foreach (var source in sources)
        {
            Assert.Equal(
                ExpectedPrefix(source, FixedString32.Capacity),
                FixedString32.From(source).AsSpan().ToArray());
            Assert.Equal(
                ExpectedPrefix(source, FixedString64.Capacity),
                FixedString64.From(source).AsSpan().ToArray());
            Assert.Equal(
                ExpectedPrefix(source, FixedString256.Capacity),
                FixedString256.From(source).AsSpan().ToArray());
        }
    }

    [Fact]
    public void Join_AddsTheSeparatorAndNeverSplitsARune()
    {
        var joined = FixedString64.Join(FixedString64.From("[GM]"), FixedString64.From("Alice"));
        Assert.Equal("[GM] Alice", joined.ToString());

        var narrow = FixedString64.Join(FixedString64.From("[GM]"), FixedString64.From(new string('界', 30)));
        Assert.Equal(62, narrow.Length);
        Assert.Equal("[GM] " + new string('界', 19), narrow.ToString());
    }

    [Fact]
    public void Equality_ComparesStoredBytes()
    {
        var first = FixedString32.From("same");
        var second = FixedString32.From("same");
        var different = FixedString32.From("samf");

        Assert.True(first == second);
        Assert.False(first != second);
        Assert.True(first.Equals(second));
        Assert.True(first.Equals((object)second));
        Assert.False(first.Equals("same"));
        Assert.Equal(first.GetHashCode(), second.GetHashCode());

        Assert.True(first != different);
        Assert.False(first.Equals(different));
        Assert.NotEqual(first.GetHashCode(), different.GetHashCode());
    }

    [Fact]
    public void Equality_DistinguishesEmptyFromWhitespace()
    {
        Assert.NotEqual(FixedString64.From(string.Empty), FixedString64.From(" "));
        Assert.NotEqual(FixedString64.From("a"), FixedString64.From("a "));
    }

    [Fact]
    public void HashCode_DependsOnlyOnTheBytes()
    {
        Assert.Equal(
            FixedString32.From("shared").GetHashCode(),
            FixedString256.From("shared").GetHashCode());
    }

    [Fact]
    public void Types_AreUnmanaged()
    {
        // The generic constraint is the assertion: a managed field would not compile.
        AssertUnmanaged<FixedString32>();
        AssertUnmanaged<FixedString64>();
        AssertUnmanaged<FixedString256>();
    }

    [Fact]
    public void Layout_SizesMatchTheDeclaredContract()
    {
        // Inline byte buffer plus the length field, with no padding. Component layouts, protocol
        // frames, and content snapshots depend on these exact sizes.
        Assert.Equal(FixedString32.Capacity + 1, Unsafe.SizeOf<FixedString32>());
        Assert.Equal(FixedString64.Capacity + 1, Unsafe.SizeOf<FixedString64>());
        Assert.Equal(FixedString256.Capacity + 2, Unsafe.SizeOf<FixedString256>());

        Assert.Equal(33, Unsafe.SizeOf<FixedString32>());
        Assert.Equal(65, Unsafe.SizeOf<FixedString64>());
        Assert.Equal(258, Unsafe.SizeOf<FixedString256>());
    }

    [Fact]
    public void CopyTo_WritesTheStoredBytes()
    {
        var value = FixedString64.From("player one");
        var destination = new byte[FixedString64.Capacity];

        value.CopyTo(destination);

        Assert.Equal(Encoding.UTF8.GetBytes("player one"), destination[..value.Length]);
        Assert.All(destination[value.Length..], stored => Assert.Equal(0, stored));
    }

    [Fact]
    public void TryCopyTo_RejectsAShortDestinationWithoutWriting()
    {
        var value = FixedString32.From("player");
        var destination = new byte[value.Length - 1];

        Assert.False(value.TryCopyTo(destination));
        Assert.All(destination, stored => Assert.Equal(0, stored));
        Assert.Throws<ArgumentException>(() => value.CopyTo(destination));
    }

    [Fact]
    public void CopyTo_WorksOnAByValuePropertyResult()
    {
        // Copying from a property result is the intended alternative to holding AsSpan() on the copy.
        var destination = new byte[FixedString32.Capacity];

        PropertyValue.CopyTo(destination);

        Assert.Equal(Encoding.UTF8.GetBytes("property"), destination[..PropertyValue.Length]);
    }

    [Fact]
    public void CopyTo_CopiesEmptyValuesAsZeroBytes()
    {
        var value = FixedString32.From(string.Empty);
        var destination = new byte[4];

        value.CopyTo(destination);

        Assert.True(value.IsEmpty);
        Assert.All(destination, stored => Assert.Equal(0, stored));
    }

    [Fact]
    public void LoneSurrogate_IsEncodedAsTheReplacementCharacter()
    {
        var value = FixedString32.From("\uD800");

        Assert.Equal(3, value.Length);
        Assert.Equal("\uFFFD", value.ToString());
        Assert.Equal([0xEF, 0xBF, 0xBD], value.AsSpan().ToArray());
    }

    [Fact]
    public void LoneSurrogates_InLongInput_StillProduceValidUtf8()
    {
        var source = string.Concat(Enumerable.Repeat("\uD800", 40)) + new string('é', 40);

        var narrow = FixedString32.From(source);
        AssertBytesAreValidUtf8(narrow.AsSpan(), narrow.ToString(), FixedString32.Capacity);

        var medium = FixedString64.From(source);
        AssertBytesAreValidUtf8(medium.AsSpan(), medium.ToString(), FixedString64.Capacity);

        var wide = FixedString256.From(source);
        AssertBytesAreValidUtf8(wide.AsSpan(), wide.ToString(), FixedString256.Capacity);
    }

    private static FixedString32 PropertyValue => FixedString32.From("property");

    private static void AssertDecodesWithoutReplacement(FixedString32 value) =>
        AssertValidUtf8(value.AsSpan(), value.ToString(), FixedString32.Capacity);

    private static void AssertDecodesWithoutReplacement(FixedString64 value) =>
        AssertValidUtf8(value.AsSpan(), value.ToString(), FixedString64.Capacity);

    private static void AssertDecodesWithoutReplacement(FixedString256 value) =>
        AssertValidUtf8(value.AsSpan(), value.ToString(), FixedString256.Capacity);

    private static void AssertBytesAreValidUtf8(ReadOnlySpan<byte> span, string decoded, int capacity)
    {
        Assert.InRange(span.Length, 0, capacity);
        Assert.Equal(span.ToArray(), Encoding.UTF8.GetBytes(decoded));
    }

    private static void AssertValidUtf8(ReadOnlySpan<byte> span, string decoded, int capacity)
    {
        Assert.InRange(span.Length, 0, capacity);
        Assert.Equal(span.ToArray(), Encoding.UTF8.GetBytes(decoded));
        Assert.DoesNotContain('\uFFFD', decoded);
    }

    private static byte[] ExpectedPrefix(string source, int capacity)
    {
        var prefix = new List<byte>(capacity);
        Span<byte> bytes = stackalloc byte[4];

        foreach (var rune in source.EnumerateRunes())
        {
            var written = rune.EncodeToUtf8(bytes);
            if (prefix.Count + written > capacity)
            {
                break;
            }

            for (var i = 0; i < written; i++)
            {
                prefix.Add(bytes[i]);
            }
        }

        return prefix.ToArray();
    }

    private static void AssertUnmanaged<T>()
        where T : unmanaged
    {
    }
}
