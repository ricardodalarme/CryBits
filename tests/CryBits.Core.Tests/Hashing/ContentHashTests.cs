using System.Text;
using CryBits.Core.Hashing;

namespace CryBits.Core.Tests.Hashing;

public sealed class ContentHashTests
{
    private const string EmptySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
    private const string AbcSha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
    private const string HelloWorldSha256 = "b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9";

    [Fact]
    public void Empty_IsTheDefaultValue()
    {
        Assert.Equal(default(ContentHash), ContentHash.Empty);
        Assert.Equal(ContentHash.Empty, default(ContentHash));
        Assert.True(ContentHash.Empty == default);
        Assert.Equal(new string('0', 64), ContentHash.Empty.ToHex());
    }

    [Fact]
    public void From_EmptyInput_MatchesTheEmptySha256Vector()
    {
        var hash = ContentHash.From([]);

        Assert.Equal(EmptySha256, hash.ToHex());
        Assert.NotEqual(ContentHash.Empty, hash);
    }

    [Fact]
    public void FromUtf8_MatchesKnownSha256Vectors()
    {
        Assert.Equal(AbcSha256, ContentHash.FromUtf8("abc").ToHex());
        Assert.Equal(HelloWorldSha256, ContentHash.FromUtf8("hello world").ToHex());
    }

    [Theory]
    [InlineData(55, "1deace58c745f3ecadde68a5923f494c3703fa73f0306483ccb898a5826e8d70")]
    [InlineData(56, "06dbe23685750e4d3881ded95047abaf93fa8f9c5d3501dc57c717a72ff1398e")]
    [InlineData(64, "dfa798724b1a8014994f363e5da7474ed26ce3757fb29e07aa47ad5a9352d37b")]
    [InlineData(65, "dd2eab5a5507d7717c63ce953d9ac61752c21e664425ad1227054722a0d97f69")]
    public void From_Sha256PaddingBoundaries_MatchTheReferenceDigest(int length, string expected)
    {
        // 55 bytes is the largest single-block message, 56 forces a second padding block, and 64/65
        // straddle the block size, so the wrapping around SHA-256 is pinned at both edges.
        var data = new byte[length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(((i * 7) + 3) % 251);
        }

        var hash = ContentHash.From(data);

        Assert.Equal(expected, hash.ToHex());
        Assert.Equal(hash, ContentHash.Parse(expected));
        Assert.NotEqual(ContentHash.Empty, hash);
    }

    [Fact]
    public void FromUtf8_MatchesTheUtf8Bytes()
    {
        const string Text = "héllo, 世界 🎮";

        Assert.Equal(ContentHash.From(Encoding.UTF8.GetBytes(Text)), ContentHash.FromUtf8(Text));
    }

    [Fact]
    public void FromUtf8_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => ContentHash.FromUtf8(null!));
    }

    [Fact]
    public void ToHex_IsLowercaseAndFixedLength()
    {
        var hex = ContentHash.FromUtf8("abc").ToHex();

        Assert.Equal(64, hex.Length);
        Assert.Equal(hex.ToLowerInvariant(), hex);
        Assert.All(hex, character => Assert.True(char.IsAsciiHexDigitLower(character)));
    }

    [Fact]
    public void Parse_RoundTripsThroughToHex()
    {
        var original = ContentHash.FromUtf8("round trip");

        Assert.Equal(original, ContentHash.Parse(original.ToHex()));
        Assert.Equal(original, ContentHash.Parse(original.ToHex().ToUpperInvariant()));
    }

    [Fact]
    public void Parse_EmptyHexIsTheEmptyHash()
    {
        Assert.Equal(ContentHash.Empty, ContentHash.Parse(new string('0', 64)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b85")]
    [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b8550")]
    public void Parse_RejectsWrongLength(string hex)
    {
        Assert.Throws<FormatException>(() => ContentHash.Parse(hex));
    }

    [Theory]
    [InlineData("z3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b85 ")]
    [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b8-5")]
    public void Parse_RejectsNonHexCharacters(string hex)
    {
        Assert.Throws<FormatException>(() => ContentHash.Parse(hex));
    }

    [Fact]
    public void Parse_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => ContentHash.Parse(null!));
    }

    [Fact]
    public void WriteTo_WritesTheDigestBytesInOrder()
    {
        var hash = ContentHash.FromUtf8("abc");
        Span<byte> bytes = stackalloc byte[ContentHash.Size];

        hash.WriteTo(bytes);

        Assert.Equal(Convert.FromHexString(AbcSha256), bytes.ToArray());
        Assert.Equal(ContentHash.Size, bytes.Length);
    }

    [Fact]
    public void WriteTo_AllowsALongerDestinationAndLeavesTheTailUntouched()
    {
        var hash = ContentHash.FromUtf8("abc");
        var buffer = new byte[ContentHash.Size + 4];
        buffer[^1] = 0xAA;

        hash.WriteTo(buffer);

        Assert.Equal(0xAA, buffer[^1]);
        Assert.Equal(Convert.FromHexString(AbcSha256), buffer[..ContentHash.Size]);
    }

    [Fact]
    public void WriteTo_RejectsAShortDestination()
    {
        var hash = ContentHash.FromUtf8("abc");
        var buffer = new byte[ContentHash.Size - 1];

        Assert.Throws<ArgumentException>(() => hash.WriteTo(buffer));
    }

    [Fact]
    public void Combine_IsTheSha256OfTheConcatenatedBytes()
    {
        var left = ContentHash.FromUtf8("abc");
        var right = ContentHash.FromUtf8("");

        var combined = ContentHash.Combine(left, right);

        Assert.Equal(
            "6f1290896ee81a0349174d19f4473d267a10289c40480861d5c42affffbd79f9",
            combined.ToHex());
    }

    [Fact]
    public void Combine_IsOrderSensitive()
    {
        var left = ContentHash.FromUtf8("left");
        var right = ContentHash.FromUtf8("right");

        Assert.NotEqual(ContentHash.Combine(left, right), ContentHash.Combine(right, left));
    }

    [Fact]
    public void Combine_DiffersFromItsInputs()
    {
        var hash = ContentHash.FromUtf8("value");

        Assert.NotEqual(hash, ContentHash.Combine(hash, hash));
    }

    [Fact]
    public void Combine_OfTwoEmptyHashes_IsTheSha256OfSixtyFourZeroBytes()
    {
        // The empty identity is all zeros, so combining two of them hashes a 64-byte zero buffer
        // rather than short-circuiting to Empty.
        var combined = ContentHash.Combine(ContentHash.Empty, ContentHash.Empty);

        Assert.Equal(
            "f5a5fd42d16a20302798ef6ed309979b43003d2320d9f0e8ea9831a92759fb4b",
            combined.ToHex());
        Assert.NotEqual(ContentHash.Empty, combined);
    }

    [Fact]
    public void Equality_UsesAllDigestBytes()
    {
        var hash = ContentHash.FromUtf8("abc");
        var same = ContentHash.Parse(AbcSha256);
        var different = ContentHash.FromUtf8("abcd");

        Assert.True(hash == same);
        Assert.False(hash != same);
        Assert.True(hash != different);
        Assert.False(hash == different);
        Assert.True(hash.Equals(same));
        Assert.True(hash.Equals((object)same));
        Assert.False(hash.Equals("not a hash"));
        Assert.Equal(hash.GetHashCode(), same.GetHashCode());
    }

    [Fact]
    public void GetHashCode_IsStableAcrossProcesses()
    {
        // A fixed expectation guards against replacing the hash code with a process-randomized one.
        Assert.Equal(795631636, ContentHash.FromUtf8("abc").GetHashCode());
        Assert.Equal(93671778, ContentHash.From([]).GetHashCode());
    }
}
