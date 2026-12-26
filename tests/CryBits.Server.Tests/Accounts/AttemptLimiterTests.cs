using CryBits.Server.Accounts;
using Xunit;

namespace CryBits.Server.Tests.Accounts;

public sealed class AttemptLimiterTests
{
    [Fact]
    public void Parallel_attempts_never_pass_the_limit()
    {
        var limiter = new AttemptLimiter(10, TimeSpan.FromMinutes(1));
        var taken = 0;

        Parallel.For(0, 1000, _ =>
        {
            if (limiter.TryTake("key"))
            {
                Interlocked.Increment(ref taken);
            }
        });

        Assert.Equal(10, taken);
    }

    [Fact]
    public void A_refunded_attempt_can_be_taken_again()
    {
        var limiter = new AttemptLimiter(1, TimeSpan.FromMinutes(1));
        Assert.True(limiter.TryTake("key"));

        limiter.Refund("key");

        Assert.True(limiter.TryTake("key"));
        Assert.False(limiter.TryTake("key"));
    }
}
