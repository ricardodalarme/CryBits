using CryBits.Server.Auth;

namespace CryBits.Server.Tests.Auth;

/// <summary>Verifies Argon2id hashing, verification, and rehash detection.</summary>
public sealed class Argon2IdPasswordHasherTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public void Hash_round_trips()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);

        var hash = hasher.Hash("correct horse battery staple");

        Assert.StartsWith("$argon2id$v=19$", hash, StringComparison.Ordinal);
        Assert.True(hasher.Verify(hash, "correct horse battery staple").Succeeded);
        Assert.False(hasher.Verify(hash, "wrong").Succeeded);
    }

    [Fact]
    public void Each_hash_uses_a_fresh_salt()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);

        Assert.NotEqual(hasher.Hash("same"), hasher.Hash("same"));
    }

    [Fact]
    public void Parameters_change_requests_a_rehash()
    {
        var oldHasher = new Argon2IdPasswordHasher(Fast);
        var newHasher = new Argon2IdPasswordHasher(Fast with { MemorySizeKb = 16, Iterations = 2 });

        var verdict = newHasher.Verify(oldHasher.Hash("secret"), "secret");

        Assert.True(verdict.Succeeded);
        Assert.True(verdict.NeedsRehash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("$argon2i$v=19$m=8,t=1,p=1$c2FsdHNhbHRzYWx0c2FsdA$aGFzaGhhc2hoYXNoaGFzaA")]
    [InlineData("$argon2id$v=19$m=bad,t=1,p=1$c2FsdHNhbHRzYWx0c2FsdA$aGFzaGhhc2hoYXNoaGFzaA")]
    public void Malformed_hashes_fail_closed(string encoded)
    {
        var hasher = new Argon2IdPasswordHasher(Fast);

        Assert.False(hasher.Verify(encoded, "secret").Succeeded);
    }
}
