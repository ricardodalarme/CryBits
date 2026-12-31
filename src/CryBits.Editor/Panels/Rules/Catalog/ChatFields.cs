using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using static CryBits.Editor.Panels.Rules.Catalog.RuleInputs;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class ChatFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            .. Channel("Say", c => c.Say, (c, v) => c with { Say = v }),
            .. Channel("Global", c => c.Global, (c, v) => c with { Global = v }),
            .. Channel("Party", c => c.Party, (c, v) => c with { Party = v }),
            .. Channel("Trade", c => c.Trade, (c, v) => c with { Trade = v }),
        ];

    private static IEnumerable<RuleField> Channel(
        string name,
        Func<ChatRules, ChatChannelRules> read,
        Func<ChatRules, ChatChannelRules, ChatRules> write
    )
    {
        RuleSpec Spec(
            string label,
            Func<ChatChannelRules, int> get,
            Func<ChatChannelRules, int, ChatChannelRules> set,
            FormUnit unit = FormUnit.None,
            string hint = ""
        ) =>
            new(
                $"{name}: {label}",
                r => get(read(r.Chat)),
                (r, v) => r with { Chat = write(r.Chat, set(read(r.Chat), v)) },
                unit,
                hint
            );

        yield return new ColorRuleField(
            Spec("color", c => ColorRuleField.Pack(c.Color), (c, v) => c with { Color = ColorRuleField.Unpack(v) })
        );
        yield return new NumberRuleField(
            Spec(
                "seconds between lines",
                c => c.WaitSeconds,
                (c, v) => c with { WaitSeconds = v },
                FormUnit.Seconds,
                "0 is off"
            )
        ).Range(0, ChatChannelRules.MaxWaitSeconds);
        yield return new FlagRuleField(
            Spec(
                "allow web addresses",
                c => c.AllowWebAddresses ? 1 : 0,
                (c, v) => c with { AllowWebAddresses = Flag(v) }
            )
        );
        yield return new NumberRuleField(
            Spec("minimum level to write", c => c.MinLevel, (c, v) => c with { MinLevel = v }, hint: "0 is none")
        ).Range(0);
    }
}
