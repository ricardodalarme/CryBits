using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Core.Tests.Time;

public sealed class TickContextTests
{
    [Fact]
    public void ExposesAllTimingComponents()
    {
        var revision = new ContentRevision(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var context = new TickContext(new Tick(42), new TickRate(60), revision, 0xDEADBEEFUL);

        Assert.Equal(new Tick(42), context.Tick);
        Assert.Equal(new TickRate(60), context.Rate);
        Assert.Equal(revision, context.ContentRevision);
        Assert.Equal(0xDEADBEEFUL, context.WorldSeed);
    }

    [Fact]
    public void Default_HasZeroTickAndNoContent()
    {
        var context = default(TickContext);

        Assert.Equal(Tick.Zero, context.Tick);
        Assert.True(context.ContentRevision.IsEmpty);
        Assert.Equal(0UL, context.WorldSeed);
    }

    [Fact]
    public void ValueEquality_ComparesEveryComponent()
    {
        var revision = ContentRevision.New();
        var context = new TickContext(new Tick(1), new TickRate(30), revision, 7UL);

        Assert.Equal(context, new TickContext(new Tick(1), new TickRate(30), revision, 7UL));
        Assert.NotEqual(context, context with { Tick = new Tick(2) });
        Assert.NotEqual(context, context with { Rate = new TickRate(60) });
        Assert.NotEqual(context, context with { ContentRevision = ContentRevision.New() });
        Assert.NotEqual(context, context with { WorldSeed = 8UL });
    }

    [Fact]
    public void WithExpression_ReplacesOneComponent()
    {
        var context = new TickContext(new Tick(1), new TickRate(30), ContentRevision.New(), 7UL);
        var advanced = context with { Tick = context.Tick.Next };

        Assert.Equal(new Tick(2), advanced.Tick);
        Assert.Equal(context.Rate, advanced.Rate);
        Assert.Equal(context.ContentRevision, advanced.ContentRevision);
        Assert.Equal(context.WorldSeed, advanced.WorldSeed);
    }
}
