using CryBits.Networking.Messages;
using CryBits.Server.Accounts;

namespace CryBits.Server.Tests.Accounts;

/// <summary>Verifies the account-name rules and their exact refusal reasons.</summary>
public sealed class NameRulesTests
{
    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("  a ")]
    public void Short_names_are_refused(string name) =>
        Assert.Equal(AccountError.NameTooShort, NameRules.ValidateUsername(name));

    [Theory]
    [InlineData("abcdefghijklmnopqrstu")]
    [InlineData("this_name_is_much_too_long")]
    public void Long_names_are_refused(string name) =>
        Assert.Equal(AccountError.NameTooLong, NameRules.ValidateUsername(name));

    [Theory]
    [InlineData("bad name")]
    [InlineData("bad-name")]
    [InlineData("bad.name")]
    [InlineData("bad!name")]
    [InlineData("😀😀😀")]
    public void Characters_outside_letters_digits_and_underscores_are_refused(string name) =>
        Assert.Equal(AccountError.NameHasInvalidCharacters, NameRules.ValidateUsername(name));

    [Theory]
    [InlineData("admin")]
    [InlineData("ADMINISTRATOR")]
    [InlineData("gm")]
    [InlineData("Moderator")]
    [InlineData("server")]
    [InlineData("system")]
    public void Reserved_words_are_refused(string name) =>
        Assert.Equal(AccountError.NameReserved, NameRules.ValidateUsername(name));

    [Theory]
    [InlineData("adm1n")]
    [InlineData("5ystem")]
    [InlineData("syst3m")]
    [InlineData("5y573m")]
    [InlineData("M0derator")]
    [InlineData("Аlice")]
    [InlineData("Ａlice")]
    [InlineData("Álice")]
    [InlineData("Jose\u0301")]
    public void Look_alike_names_are_refused(string name) =>
        Assert.Equal(AccountError.NameLooksLikeAnother, NameRules.ValidateUsername(name));

    [Theory]
    [InlineData("hero")]
    [InlineData("hero_1")]
    [InlineData("Alice")]
    [InlineData("abc123")]
    [InlineData("A_very_long_name_20")]
    public void Valid_names_pass(string name)
    {
        Assert.Equal(AccountError.None, NameRules.ValidateUsername(name));
        Assert.True(NameRules.IsValidUsername(name));
    }

    [Theory]
    [InlineData("Alice", "ALICE")]
    [InlineData("  alice  ", "ALICE")]
    [InlineData("Álice", "ALICE")]
    [InlineData("Jose\u0301", "JOSE")]
    [InlineData("Ａlice", "ALICE")]
    public void Normalization_folds_case_diacritics_and_compatibility_forms(string typed, string normalized) =>
        Assert.Equal(normalized, NameRules.Normalize(typed));

    [Fact]
    public void Character_names_keep_their_rules_and_reject_confusable_reserved_words()
    {
        Assert.True(NameRules.IsValidCharacterName("Alice"));
        Assert.True(NameRules.IsValidCharacterName("Sir Arthur"));
        Assert.False(NameRules.IsValidCharacterName("AB"));
        Assert.False(NameRules.IsValidCharacterName("Alice  Smith"));
        Assert.False(NameRules.IsValidCharacterName("adm1n"));
    }
}
