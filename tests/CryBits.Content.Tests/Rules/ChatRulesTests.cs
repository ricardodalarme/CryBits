using CryBits.Content.Definitions;
using CryBits.Content.Reading;
using CryBits.Content.Rules;

namespace CryBits.Content.Tests.Rules;

/// <summary>Verifies the chat settings of the rules.</summary>
public sealed class ChatRulesTests
{
    /// <summary>A changed channel survives rules.json.</summary>
    [Fact]
    public void Chat_settings_round_trip()
    {
        var chat = ChatRules.Default;
        var rules = GameRules.Default with
        {
            Chat = chat with { Trade = new ChatChannelRules(new LookTint(1, 2, 3), 4, true, 5) },
        };

        Assert.Equal(rules, RulesJson.Read(RulesJson.Write(rules)));
    }

    /// <summary>A wait out of range is refused.</summary>
    [Fact]
    public void A_wait_out_of_range_is_refused()
    {
        var chat = ChatRules.Default;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            GameRules.Default with
            {
                Chat = chat with { Say = chat.Say with { WaitSeconds = -1 } },
            }
        );
    }
}
