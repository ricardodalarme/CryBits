using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Core.Tests.Determinism;

// The expected seeds in this file are a permanent replay contract. They pin the exact seed that
// every tick, zone, and stream derives from. Never regenerate them to make a change pass: if one
// fails, the derivation changed and recorded replays would diverge.
public sealed class DeterministicSeedTests
{
    private static readonly ZoneId Zone = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));

    [Fact]
    public void Derive_WithZoneTickAndStream_MatchesGoldenSeed()
    {
        var seed = DeterministicSeed.Derive(0xC0FFEE, Zone, new Tick(42), RandomStream.Loot);

        Assert.Equal(0xECCDAC104A55C067UL, seed);
    }

    [Fact]
    public void Derive_WithWorldAndStream_MatchesGoldenSeed()
    {
        Assert.Equal(0x1E5791C94CEC7DF1UL, DeterministicSeed.Derive(1, RandomStream.Content));
        Assert.Equal(0x63A183183ED6D2E0UL, DeterministicSeed.Derive(0, RandomStream.Loot));
    }

    [Fact]
    public void Derive_IsReproducible()
    {
        var first = DeterministicSeed.Derive(123, Zone, new Tick(55), RandomStream.Ai);
        var second = DeterministicSeed.Derive(123, Zone, new Tick(55), RandomStream.Ai);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Derive_DiffersPerStream()
    {
        var loot = DeterministicSeed.Derive(1, Zone, Tick.Zero, RandomStream.Loot);
        var ai = DeterministicSeed.Derive(1, Zone, Tick.Zero, RandomStream.Ai);

        Assert.NotEqual(loot, ai);
    }

    [Fact]
    public void Derive_DiffersPerTick()
    {
        var first = DeterministicSeed.Derive(1, Zone, Tick.Zero, RandomStream.Combat);
        var second = DeterministicSeed.Derive(1, Zone, Tick.Zero.Next, RandomStream.Combat);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Derive_DiffersPerZone()
    {
        var first = DeterministicSeed.Derive(1, Zone, Tick.Zero, RandomStream.Spawn);
        var second = DeterministicSeed.Derive(1, ZoneId.Empty, Tick.Zero, RandomStream.Spawn);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Derive_DiffersPerWorldSeed()
    {
        var first = DeterministicSeed.Derive(1, Zone, Tick.Zero, RandomStream.Weather);
        var second = DeterministicSeed.Derive(2, Zone, Tick.Zero, RandomStream.Weather);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Derive_UsesEveryZoneByte()
    {
        var first = new ZoneId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var second = new ZoneId(Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.NotEqual(
            DeterministicSeed.Derive(0, first, Tick.Zero, RandomStream.Party),
            DeterministicSeed.Derive(0, second, Tick.Zero, RandomStream.Party)
        );
    }

    [Fact]
    public void Derive_WithZoneAndWithoutZone_AreDifferentDomains()
    {
        var zoned = DeterministicSeed.Derive(1, ZoneId.Empty, Tick.Zero, RandomStream.Trade);
        var unzoned = DeterministicSeed.Derive(1, RandomStream.Trade);

        Assert.NotEqual(zoned, unzoned);
    }

    [Fact]
    public void Derive_FeedsUsableGenerators()
    {
        var seed = DeterministicSeed.Derive(7, Zone, new Tick(3), RandomStream.Loot);
        var random = DeterministicRandom.Create(seed);

        Assert.NotEqual(random.NextUInt64(), random.NextUInt64());
    }
}
