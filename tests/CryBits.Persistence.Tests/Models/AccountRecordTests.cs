using CryBits.Persistence.Models;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies the durable account record shape and immutability.</summary>
public sealed class AccountRecordTests
{
    /// <summary>Construction preserves every durable field.</summary>
    [Fact]
    public void Construction_preserves_fields()
    {
        var account = TestData.Account();

        Assert.Equal(TestData.AccountId, account.Id);
        Assert.Equal("alice", account.UsernameNormalized);
        Assert.Equal("Alice", account.UsernameDisplay);
        Assert.Equal("hash:alice", account.PasswordHash);
        Assert.Equal("bcrypt", account.PasswordScheme);
        Assert.Equal(1, account.Access);
        Assert.Equal(1, account.Status);
        Assert.Equal(0, account.Version);
        Assert.Equal(TestData.Created, account.CreatedAt);
        Assert.Equal(TestData.Created, account.UpdatedAt);
    }

    /// <summary>Credential material never appears in the record text.</summary>
    [Fact]
    public void To_string_redacts_credentials()
    {
        var account = TestData.Account();

        var text = account.ToString();

        Assert.DoesNotContain("hash:alice", text, StringComparison.Ordinal);
        Assert.DoesNotContain("bcrypt", text, StringComparison.Ordinal);
        Assert.Contains("alice", text, StringComparison.Ordinal);
        Assert.Contains("Version = 0", text, StringComparison.Ordinal);
    }

    /// <summary>A <c>with</c> expression produces a new value and leaves the original untouched.</summary>
    [Fact]
    public void With_expression_does_not_mutate_original()
    {
        var account = TestData.Account();
        var renamed = account with { UsernameDisplay = "Alice II", UpdatedAt = TestData.Updated };

        Assert.NotSame(account, renamed);
        Assert.Equal("Alice", account.UsernameDisplay);
        Assert.Equal("Alice II", renamed.UsernameDisplay);
        Assert.Equal(TestData.Created, account.UpdatedAt);
        Assert.Equal(TestData.Updated, renamed.UpdatedAt);
    }

    /// <summary>An empty identity or blank text is a shape violation.</summary>
    [Fact]
    public void Invalid_shape_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => TestData.Account(id: Guid.Empty));
        Assert.Throws<ArgumentException>(() => TestData.Account(usernameNormalized: " ", usernameDisplay: "Alice"));
        Assert.Throws<ArgumentException>(() => TestData.Account(usernameNormalized: "alice", usernameDisplay: " "));
        Assert.Throws<ArgumentException>(() => TestData.Account() with { PasswordHash = "" });
        Assert.Throws<ArgumentException>(() => TestData.Account() with { PasswordScheme = "" });
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.Account(version: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.Account() with { Version = -1 });
    }

    /// <summary>The recovery-code hash is optional, validated, and redacted from the record text.</summary>
    [Fact]
    public void Recovery_code_material_is_optional_validated_and_redacted()
    {
        var account = TestData.Account() with
        {
            RecoveryCodeHash = "recovery-hash-value",
            RecoveryCodeScheme = "argon2id",
        };

        Assert.Equal("recovery-hash-value", account.RecoveryCodeHash);
        Assert.Equal("argon2id", account.RecoveryCodeScheme);
        Assert.DoesNotContain("recovery-hash-value", account.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("argon2id", account.ToString(), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => TestData.Account() with { RecoveryCodeHash = " " });
        Assert.Throws<ArgumentException>(() => TestData.Account() with { RecoveryCodeScheme = " " });
    }

    /// <summary>Accounts compare by durable value, not by reference.</summary>
    [Fact]
    public void Equality_is_by_value()
    {
        var first = TestData.Account();
        var second = TestData.Account();

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }
}
