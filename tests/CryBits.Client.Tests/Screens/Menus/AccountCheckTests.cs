using CryBits.Client.Screens.Menus;

namespace CryBits.Client.Tests.Screens.Menus;

public sealed class AccountCheckTests
{
    [Theory]
    [InlineData("ab", "password-1", "password-1", "user name")]
    [InlineData("hero", "short", "short", "8 or more")]
    [InlineData("hero", "password-1", "password-2", "not the same")]
    public void A_bad_new_account_is_explained_before_the_server_is_asked(
        string user,
        string password,
        string again,
        string reason
    ) => Assert.Contains(reason, MenusWindow.CheckNewAccount(user, password, again), StringComparison.Ordinal);

    [Fact]
    public void A_good_new_account_passes() =>
        Assert.Null(MenusWindow.CheckNewAccount("hero_1", "password-1", "password-1"));
}
