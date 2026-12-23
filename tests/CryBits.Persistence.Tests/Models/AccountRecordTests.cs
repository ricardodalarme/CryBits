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
        var account = TestData.Account(
            recoveryCodeHash: "recovery-hash-value",
            recoveryCodeScheme: "argon2id");

        Assert.Equal("recovery-hash-value", account.RecoveryCodeHash);
        Assert.Equal("argon2id", account.RecoveryCodeScheme);
        Assert.DoesNotContain("recovery-hash-value", account.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("argon2id", account.ToString(), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => TestData.Account() with { RecoveryCodeHash = " " });
        Assert.Throws<ArgumentException>(() => TestData.Account() with { RecoveryCodeScheme = " " });
    }

    /// <summary>Email and reset-token material are optional, validated and redacted.</summary>
    [Fact]
    public void Email_and_reset_token_material_are_validated_and_redacted()
    {
        var expires = TestData.Updated.AddMinutes(15);
        var account = TestData.Account(
            email: "alice@example.test",
            passwordResetTokenHash: "token-hash",
            passwordResetTokenScheme: "argon2id",
            passwordResetTokenExpiresAt: expires);

        Assert.Equal("alice@example.test", account.Email);
        Assert.Equal("token-hash", account.PasswordResetTokenHash);
        Assert.Equal("argon2id", account.PasswordResetTokenScheme);
        Assert.Equal(expires, account.PasswordResetTokenExpiresAt);
        Assert.DoesNotContain("alice@example.test", account.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("token-hash", account.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("argon2id", account.ToString(), StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => TestData.Account(email: " "));
        Assert.Throws<ArgumentException>(() => TestData.Account(email: new string('a', 255)));
        Assert.Throws<ArgumentException>(() => TestData.Account(passwordResetTokenHash: "hash-only"));
        Assert.Throws<ArgumentException>(() => TestData.Account(passwordResetTokenScheme: "scheme-only"));
        Assert.Throws<ArgumentException>(() => TestData.Account(
            passwordResetTokenHash: "hash",
            passwordResetTokenScheme: "argon2id"));
        Assert.Throws<ArgumentException>(() => TestData.Account(passwordResetTokenExpiresAt: expires));
    }

    /// <summary>Combined reset-token and email transitions apply together.</summary>
    [Fact]
    public void Reset_token_and_email_transitions_apply_together()
    {
        var expires = TestData.Updated.AddMinutes(15);
        var account = TestData.Account();

        var withToken = account.WithPasswordResetToken("token-hash", "argon2id", expires);
        Assert.Equal("token-hash", withToken.PasswordResetTokenHash);
        Assert.Equal("argon2id", withToken.PasswordResetTokenScheme);
        Assert.Equal(expires, withToken.PasswordResetTokenExpiresAt);
        Assert.Null(account.PasswordResetTokenHash);

        var cleared = withToken.WithoutPasswordResetToken();
        Assert.Null(cleared.PasswordResetTokenHash);
        Assert.Null(cleared.PasswordResetTokenScheme);
        Assert.Null(cleared.PasswordResetTokenExpiresAt);

        var emailed = account.WithEmail("alice@example.test");
        Assert.Equal("alice@example.test", emailed.Email);
        Assert.Null(emailed.WithEmail(null).Email);

        Assert.Throws<ArgumentException>(() => account.WithPasswordResetToken("hash", null, expires));
        Assert.Throws<ArgumentException>(() => account.WithPasswordResetToken("hash", "argon2id", null));
        Assert.Throws<ArgumentException>(() => account.WithPasswordResetToken(null, null, expires));
    }

    /// <summary>The recovery hash and scheme must be both present or both absent.</summary>
    [Fact]
    public void Recovery_code_hash_and_scheme_are_a_pair()
    {
        Assert.Null(TestData.Account().RecoveryCodeHash);
        Assert.Null(TestData.Account().RecoveryCodeScheme);
        Assert.Throws<ArgumentException>(() => TestData.Account(recoveryCodeHash: "hash-only"));
        Assert.Throws<ArgumentException>(() => TestData.Account(recoveryCodeScheme: "argon2id-only"));
        Assert.Throws<ArgumentException>(() => TestData.Account() with { RecoveryCodeHash = "hash-only" });
        Assert.Throws<ArgumentException>(() => TestData.Account() with { RecoveryCodeScheme = "argon2id-only" });

        var paired = TestData.Account(recoveryCodeHash: "hash", recoveryCodeScheme: "argon2id");
        var updated = paired with { RecoveryCodeHash = "new-hash", RecoveryCodeScheme = "new-scheme" };
        Assert.Equal("new-hash", updated.RecoveryCodeHash);
        Assert.Equal("new-scheme", updated.RecoveryCodeScheme);
        Assert.Throws<ArgumentException>(() => paired with { RecoveryCodeHash = null });
        Assert.Throws<ArgumentException>(() => paired with { RecoveryCodeScheme = null });
    }

    /// <summary>Combined recovery-code transitions rotate or clear the pair in one step.</summary>
    [Fact]
    public void Recovery_code_pair_transitions_apply_both_halves_together()
    {
        var paired = TestData.Account(recoveryCodeHash: "hash", recoveryCodeScheme: "argon2id");

        var rotated = paired.WithRecoveryCode("new-hash", "new-scheme");
        Assert.Equal("new-hash", rotated.RecoveryCodeHash);
        Assert.Equal("new-scheme", rotated.RecoveryCodeScheme);
        Assert.Equal("hash", paired.RecoveryCodeHash);
        Assert.Equal("argon2id", paired.RecoveryCodeScheme);

        var cleared = paired.WithoutRecoveryCode();
        Assert.Null(cleared.RecoveryCodeHash);
        Assert.Null(cleared.RecoveryCodeScheme);
        Assert.Equal("hash", paired.RecoveryCodeHash);
        Assert.Equal("argon2id", paired.RecoveryCodeScheme);

        var added = TestData.Account().WithRecoveryCode("hash", "argon2id");
        Assert.Equal("hash", added.RecoveryCodeHash);
        Assert.Equal("argon2id", added.RecoveryCodeScheme);

        Assert.Throws<ArgumentException>(() => paired.WithRecoveryCode("hash-only", null));
        Assert.Throws<ArgumentException>(() => paired.WithRecoveryCode(null, "scheme-only"));
        Assert.Throws<ArgumentException>(() => paired.WithRecoveryCode(" ", "scheme"));
    }

    /// <summary>A password transition replaces the password material and timestamp only.</summary>
    [Fact]
    public void With_password_replaces_password_material_and_updated_at()
    {
        var account = TestData.Account(
            recoveryCodeHash: "hash",
            recoveryCodeScheme: "argon2id");

        var changed = account.WithPassword("new-password-hash", "new-scheme", TestData.Updated);

        Assert.Equal("new-password-hash", changed.PasswordHash);
        Assert.Equal("new-scheme", changed.PasswordScheme);
        Assert.Equal(TestData.Updated, changed.UpdatedAt);
        Assert.Equal("hash", changed.RecoveryCodeHash);
        Assert.Equal("argon2id", changed.RecoveryCodeScheme);
        Assert.Equal("hash:alice", account.PasswordHash);
        Assert.Equal(TestData.Created, account.UpdatedAt);
        Assert.Throws<ArgumentException>(() => account.WithPassword(" ", "scheme", TestData.Updated));
        Assert.Throws<ArgumentException>(() => account.WithPassword("hash", "", TestData.Updated));
    }

    /// <summary>The recovery hash and scheme enforce the durable column lengths.</summary>
    [Fact]
    public void Recovery_code_fields_reject_values_over_the_column_length()
    {
        Assert.Throws<ArgumentException>(() => TestData.Account(
            recoveryCodeHash: new string('h', 257),
            recoveryCodeScheme: "argon2id"));
        Assert.Throws<ArgumentException>(() => TestData.Account(
            recoveryCodeHash: "hash",
            recoveryCodeScheme: new string('s', 65)));

        var maximum = TestData.Account(
            recoveryCodeHash: new string('h', 256),
            recoveryCodeScheme: new string('s', 64));
        Assert.Equal(256, maximum.RecoveryCodeHash!.Length);
        Assert.Equal(64, maximum.RecoveryCodeScheme!.Length);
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
