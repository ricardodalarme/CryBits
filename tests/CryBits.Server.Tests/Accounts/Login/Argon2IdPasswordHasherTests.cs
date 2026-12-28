using CryBits.Server.Accounts.Login;

namespace CryBits.Server.Tests.Accounts.Login;

/// <summary>Verifies Argon2id hashing, verification, and rehash detection.</summary>
public sealed class Argon2IdPasswordHasherTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public async Task Hash_round_trips()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);

        var hash = await hasher.HashAsync("correct horse battery staple", TestContext.Current.CancellationToken);

        Assert.StartsWith("$argon2id$v=19$", hash, StringComparison.Ordinal);
        Assert.True(
            (
                await hasher.VerifyAsync(hash, "correct horse battery staple", TestContext.Current.CancellationToken)
            ).Succeeded
        );
        Assert.False((await hasher.VerifyAsync(hash, "wrong", TestContext.Current.CancellationToken)).Succeeded);
    }

    [Fact]
    public async Task Each_hash_uses_a_fresh_salt()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);

        Assert.NotEqual(
            await hasher.HashAsync("same", TestContext.Current.CancellationToken),
            await hasher.HashAsync("same", TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task Parameters_change_requests_a_rehash()
    {
        var oldHasher = new Argon2IdPasswordHasher(Fast);
        var newHasher = new Argon2IdPasswordHasher(Fast with { MemorySizeKb = 16, Iterations = 2 });

        var verdict = await newHasher.VerifyAsync(
            await oldHasher.HashAsync("secret", TestContext.Current.CancellationToken),
            "secret",
            TestContext.Current.CancellationToken
        );

        Assert.True(verdict.Succeeded);
        Assert.True(verdict.NeedsRehash);
    }

    [Fact]
    public Task Configured_costs_above_the_decode_bound_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Argon2IdPasswordHasher(new Argon2Parameters(Argon2Parameters.MaxDecodedMemorySizeKb + 1, 1, 1))
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Argon2IdPasswordHasher(new Argon2Parameters(8, Argon2Parameters.MaxDecodedIterations + 1, 1))
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Argon2IdPasswordHasher(new Argon2Parameters(8, 1, Argon2Parameters.MaxDecodedParallelism + 1))
        );
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Stored_cost_above_the_decode_bound_is_rejected_without_deriving()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        const string Oversized = "$argon2id$v=19$m=268435456,t=1,p=1$c2FsdHNhbHRzYWx0c2FsdA$aGFzaGhhc2hoYXNoaGFzaA";

        Assert.False((await hasher.VerifyAsync(Oversized, "secret", TestContext.Current.CancellationToken)).Succeeded);
    }

    [Fact]
    public async Task Configured_cost_is_encoded_in_the_hash()
    {
        var hasher = new Argon2IdPasswordHasher(new Argon2Parameters(16, 2, 1, 32, 1));

        var hash = await hasher.HashAsync("secret", TestContext.Current.CancellationToken);

        Assert.Contains("m=16,t=2,p=1", hash, StringComparison.Ordinal);
        Assert.True((await hasher.VerifyAsync(hash, "secret", TestContext.Current.CancellationToken)).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("$argon2i$v=19$m=8,t=1,p=1$c2FsdHNhbHRzYWx0c2FsdA$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=bad,t=1,p=1$c2FsdHNhbHRzYWx0c2FsdA$aGFzaGhhc2hoYXNoaGFzaA")]
    public async Task Malformed_hashes_fail_closed(string encoded)
    {
        var hasher = new Argon2IdPasswordHasher(Fast);

        Assert.False((await hasher.VerifyAsync(encoded, "secret", TestContext.Current.CancellationToken)).Succeeded);
    }
}
