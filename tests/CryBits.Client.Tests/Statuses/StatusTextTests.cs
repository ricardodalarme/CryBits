using CryBits.Client.Statuses;
using Xunit;

namespace CryBits.Client.Tests.Statuses;

public sealed class StatusTextTests
{
    [Theory]
    [InlineData(300, 30, 10)]
    [InlineData(301, 30, 11)]
    [InlineData(300, 20, 15)]
    [InlineData(0, 30, 0)]
    public void The_seconds_left_follow_the_rate_of_the_server(long expiresAt, int rate, int seconds) =>
        Assert.Equal(seconds, StatusText.RemainingSeconds(expiresAt, 0, rate));
}
