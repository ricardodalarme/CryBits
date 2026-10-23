using System.Text;
using CryBits.Core.Hashing;

namespace CryBits.Core.Tests.Hashing;

// The expected digests in this file are a permanent replay contract. They pin the exact xxHash64
// output that state fingerprints, content identity, and every stored digest depend on. Never
// regenerate them to make a change pass: if one fails, the hash changed and the existing digests
// must be migrated instead.
public sealed class XxHash64Tests
{
    [Fact]
    public void Hash_EmptyInput_MatchesKnownVector()
    {
        Assert.Equal(0xEF46DB3751D8E999UL, XxHash64.Hash([]));
    }

    [Fact]
    public void Hash_Abc_MatchesKnownVector()
    {
        Assert.Equal(0x44BC2CF5AD770999UL, XxHash64.Hash(Encoding.UTF8.GetBytes("abc")));
    }

    [Theory]
    [InlineData("a", 0xD24EC4F1A98C6E5BUL)]
    [InlineData("message digest", 0x066ED728FCEEB3BEUL)]
    [InlineData("The quick brown fox jumps over the lazy dog", 0x0B242D361FDA71BCUL)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef", 0xE35216444A3C253BUL)]
    public void Hash_Text_MatchesKnownVectors(string text, ulong expected)
    {
        Assert.Equal(expected, XxHash64.Hash(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData(31, 0x60DD0D01083B99F0UL)]
    [InlineData(32, 0xE2DF261FC2EC30EBUL)]
    [InlineData(33, 0xB3FA465F554208A6UL)]
    public void Hash_AroundStripeBoundary_MatchesKnownVectors(int length, ulong expected)
    {
        Assert.Equal(expected, XxHash64.Hash(Enumerable.Repeat((byte)'x', length).ToArray()));
    }

    [Theory]
    [InlineData(0, 0xEF46DB3751D8E999UL)]
    [InlineData(1, 0x1F25C8D0BC1F4BB6UL)]
    [InlineData(2, 0xF5BEDEC232706303UL)]
    [InlineData(3, 0x31D2363F52E564C9UL)]
    [InlineData(4, 0x9BB64B7D66EE9FDAUL)]
    [InlineData(5, 0xC7608EFDDB7051FEUL)]
    [InlineData(7, 0x9A7B149959CE60D8UL)]
    [InlineData(8, 0xDAB99D95C6F90092UL)]
    [InlineData(9, 0x170BB6BF975B4C02UL)]
    [InlineData(15, 0x1B47CB8243CC8E32UL)]
    [InlineData(16, 0x434850232B787BE2UL)]
    [InlineData(31, 0xA2AA5F33CC4A6119UL)]
    [InlineData(32, 0x23C3C17EF790FD97UL)]
    [InlineData(33, 0x50A7CFC7BA588784UL)]
    [InlineData(63, 0xF1438F15B9ED16E9UL)]
    [InlineData(64, 0x2CD990A1BEED6894UL)]
    [InlineData(65, 0xC763DA59981E980EUL)]
    [InlineData(100, 0x778E26DF8290F456UL)]
    [InlineData(255, 0xDDE56EF0B6572B40UL)]
    public void Hash_LengthSweep_MatchesReferenceValues(int length, ulong expected)
    {
        var data = new byte[length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(((i * 7) + 3) % 251);
        }

        Assert.Equal(expected, XxHash64.Hash(data));
    }

    [Theory]
    [InlineData("", 1UL, 0xD5AFBA1336A3BE4BUL)]
    [InlineData("abc", 1UL, 0xBEA9CA8199328908UL)]
    [InlineData("", 42UL, 0x98B1582B0977E704UL)]
    [InlineData("abc", 42UL, 0x13C1D910702770E6UL)]
    [InlineData("", ulong.MaxValue, 0x298F4C84B24F5380UL)]
    [InlineData("abc", ulong.MaxValue, 0x28306E589CC02176UL)]
    public void Hash_Seeded_MatchesKnownVectors(string text, ulong seed, ulong expected)
    {
        Assert.Equal(expected, XxHash64.Hash(Encoding.UTF8.GetBytes(text), seed));
    }

    [Theory]
    [InlineData(0UL, 0x34C96ACDCADB1BBBUL)]
    [InlineData(1UL, 0x9F29CB17A2A49995UL)]
    [InlineData(0x0102030405060708UL, 0xBAB76E99C6604CB2UL)]
    [InlineData(ulong.MaxValue, 0x85D136ADB773C6C9UL)]
    public void Hash_UInt64_MatchesKnownVectors(ulong value, ulong expected)
    {
        Assert.Equal(expected, XxHash64.Hash(value));
    }

    [Fact]
    public void Hash_UInt64_HashesTheLittleEndianBytes()
    {
        var value = 0x0102030405060708UL;
        byte[] bytes = [0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01];

        Assert.Equal(XxHash64.Hash(bytes), XxHash64.Hash(value));
    }

    [Fact]
    public void Hash_IsSensitiveToEveryByte()
    {
        var baseline = XxHash64.Hash(Enumerable.Repeat((byte)0, 40).ToArray());

        for (var index = 0; index < 40; index++)
        {
            var data = new byte[40];
            data[index] = 1;

            Assert.NotEqual(baseline, XxHash64.Hash(data));
        }
    }

    [Fact]
    public void Hash_IsOrderSensitive()
    {
        byte[] ascending = [1, 2, 3, 4, 5];
        byte[] descending = [5, 4, 3, 2, 1];

        Assert.NotEqual(XxHash64.Hash(ascending), XxHash64.Hash(descending));
    }

    [Fact]
    public void Hash_SeededEmptyInputDependsOnTheSeed()
    {
        Assert.NotEqual(XxHash64.Hash([], 1), XxHash64.Hash([], 2));
    }

    [Theory]
    [InlineData(1 << 20, 0x56CC6397A0A35D33UL)]
    [InlineData((1 << 20) + 3, 0xD0B8ED81455A77FBUL)]
    [InlineData((1 << 20) + 5, 0x9D3706378E3348EDUL)]
    [InlineData((1 << 20) + 7, 0xBFE6954B71956788UL)]
    [InlineData((1 << 20) + 8, 0x29AA038C09901EEBUL)]
    public void Hash_LargeSpan_MatchesReferenceValues(int length, ulong expected)
    {
        // A megabyte exercises thousands of stripes plus every tail shape (no tail, 4-byte tail,
        // and 1..3 trailing bytes) without approaching the >2 GiB int-overflow edge, which cannot be
        // allocated in a unit test and is covered by the subtraction arithmetic in the tail loops.
        var data = new byte[length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(((i * 7) + 3) % 251);
        }

        Assert.Equal(expected, XxHash64.Hash(data));
    }
}
