using CryBits.Networking.Framing;

namespace CryBits.Networking.Tests.Framing;

/// <summary>CRC-32C coverage against the standard check vector and segmentation.</summary>
public sealed class Crc32CTests
{
    [Fact]
    public void Compute_EmptyInput_IsZero()
    {
        Assert.Equal(0u, Crc32C.Compute([]));
    }

    [Fact]
    public void Compute_StandardCheckVector_Matches()
    {
        // The CRC-32C check value of "123456789" is 0xE3069283.
        var data = "123456789"u8.ToArray();
        Assert.Equal(0xE3069283u, Crc32C.Compute(data));
    }

    [Fact]
    public void Compute_SegmentedSequence_MatchesContiguous()
    {
        var data = "the quick brown fox jumps over the lazy dog"u8.ToArray();
        var sequence = FrameTestData.MultiSegment(data.AsMemory(0, 11), data.AsMemory(11, 17), data.AsMemory(28));

        Assert.Equal(Crc32C.Compute(data), Crc32C.Compute(sequence));
    }

    [Fact]
    public void Compute_ChangingOneByte_ChangesTheChecksum()
    {
        var payload = FrameTestData.Payload(64);
        var original = Crc32C.Compute(payload);
        payload[17] ^= 0x01;
        Assert.NotEqual(original, Crc32C.Compute(payload));
    }
}
