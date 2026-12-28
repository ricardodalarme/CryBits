using System.Text.RegularExpressions;
using CryBits.Server.Accounts.Login;

namespace CryBits.Server.Tests.Accounts.Login;

/// <summary>Verifies recovery-code shape, uniqueness and normalization.</summary>
public sealed class RecoveryCodesTests
{
    [Fact]
    public void Generated_codes_have_four_groups_of_four_unambiguous_characters()
    {
        for (var index = 0; index < 64; index++)
        {
            var code = RecoveryCodes.Generate();

            Assert.Matches(
                new Regex("^[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}-[2-9A-HJ-NP-Z]{4}$"),
                code
            );
            Assert.Equal(RecoveryCodes.CharacterCount, RecoveryCodes.Normalize(code).Length);
        }
    }

    [Fact]
    public void Generated_codes_are_not_repeated()
    {
        var codes = Enumerable.Range(0, 100).Select(_ => RecoveryCodes.Generate()).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(100, codes.Count);
    }

    [Theory]
    [InlineData("abcd-efgh-jkmn-pqrs", "ABCDEFGHJKMNPQRS")]
    [InlineData("ABCD EFGH JKMN PQRS", "ABCDEFGHJKMNPQRS")]
    [InlineData("  abcd\tEFGH_jkmn.pqrs  ", "ABCDEFGHJKMNPQRS")]
    [InlineData("abcd/efgh:jkmn-pqrs", "ABCDEFGHJKMNPQRS")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Normalization_ignores_case_separators_and_blanks(string? typed, string expected) =>
        Assert.Equal(expected, RecoveryCodes.Normalize(typed));
}
