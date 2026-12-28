using CryBits.Server.Accounts.Characters;

namespace CryBits.Server.Tests.Accounts.Characters;

public sealed class CharacterClaimsTests
{
    private static readonly Guid Character = Guid.CreateVersion7();

    [Fact]
    public async Task A_claimed_character_cannot_be_claimed_again_until_released()
    {
        var claims = new CharacterClaims();
        var first = await claims.TryClaimAsync(Character, TestContext.Current.CancellationToken);
        Assert.NotNull(first);
        Assert.Null(await claims.TryClaimAsync(Character, TestContext.Current.CancellationToken));

        first.Dispose();
        using var second = await claims.TryClaimAsync(Character, TestContext.Current.CancellationToken);
        first.Dispose();

        Assert.NotNull(second);
        Assert.Null(await claims.TryClaimAsync(Character, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_claim_waits_for_the_pending_save()
    {
        var checks = 0;
        var claims = new CharacterClaims(_ => ++checks < 3);

        using var claim = await claims.TryClaimAsync(Character, TestContext.Current.CancellationToken);

        Assert.NotNull(claim);
        Assert.Equal(3, checks);
    }

    [Fact]
    public async Task A_save_that_never_finishes_refuses_the_claim_and_holds_nothing()
    {
        var pending = true;
        var claims = new CharacterClaims(_ => pending, TimeSpan.Zero);
        Assert.Null(await claims.TryClaimAsync(Character, TestContext.Current.CancellationToken));

        pending = false;

        Assert.NotNull(await claims.TryClaimAsync(Character, TestContext.Current.CancellationToken));
    }
}
