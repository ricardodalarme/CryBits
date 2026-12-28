using CryBits.Server.Accounts.Login;

namespace CryBits.Server.Tests.Accounts.Login;

/// <summary>Which addresses share one login and sign-up budget.</summary>
public sealed class AddressKeyTests
{
    [Theory]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:bbbb::2", "2001:db8:1:2::/64")]
    [InlineData("::ffff:10.0.0.7", "10.0.0.7")]
    [InlineData("10.0.0.7", "10.0.0.7")]
    [InlineData(null, null)]
    public void An_ipv6_client_cannot_get_a_new_budget_by_changing_its_suffix(string? address, string? key) =>
        Assert.Equal(key, AttemptLimiter.AddressKey(address));
}
