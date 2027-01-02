using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using static CryBits.Editor.Panels.Rules.Catalog.RuleInputs;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class FairPlayFields
{
    public static IReadOnlyList<RuleField> All() =>
        [
            Toggle("Players can fight", f => f.PlayersCanFight, (f, v) => f with { PlayersCanFight = v }),
            Toggle("Party members can hurt each other", f => f.PartyCanHurt, (f, v) => f with { PartyCanHurt = v }),
            Number(
                    "No player combat below level",
                    f => f.ProtectedBelowLevel,
                    (f, v) => f with { ProtectedBelowLevel = v },
                    hint: "0 is off"
                )
                .Range(0),
            Number(
                    "Protection after respawn or map change",
                    f => f.ProtectionSeconds,
                    (f, v) => f with { ProtectionSeconds = v },
                    FormUnit.Seconds
                )
                .Range(0, 3600),
            Number(
                    "In combat with monsters for",
                    f => f.CombatSeconds,
                    (f, v) => f with { CombatSeconds = v },
                    FormUnit.Seconds,
                    "0 is off"
                )
                .Range(0, 3600),
            Number(
                    "Monster loot belongs to the killer",
                    f => f.LootOwnerSeconds,
                    (f, v) => f with { LootOwnerSeconds = v },
                    FormUnit.Seconds,
                    "0 is free"
                )
                .Range(0, 86400),
            Number(
                    "Dropped items stay yours",
                    f => f.DropOwnerSeconds,
                    (f, v) => f with { DropOwnerSeconds = v },
                    FormUnit.Seconds,
                    "0 is free"
                )
                .Range(0, 86400),
            Number(
                    "Items disappear from the ground after",
                    f => f.GroundSeconds,
                    (f, v) => f with { GroundSeconds = v },
                    FormUnit.Seconds
                )
                .Range(10, 86400),
            Number(
                    "Most item stacks on the ground per zone",
                    f => f.MaxGroundItems,
                    (f, v) => f with { MaxGroundItems = v }
                )
                .Range(1, 10000),
            Number(
                    "In combat with players for",
                    f => f.PlayerCombatSeconds,
                    (f, v) => f with { PlayerCombatSeconds = v },
                    FormUnit.Seconds,
                    "0 is off"
                )
                .Range(0, 3600),
            Toggle(
                "A character in combat stays in the world",
                f => f.LingerInCombat,
                (f, v) => f with { LingerInCombat = v }
            ),
            Toggle("Trade while in combat", f => f.TradeInCombat, (f, v) => f with { TradeInCombat = v }),
            Number(
                    "Largest distance to start a trade, in tiles",
                    f => f.TradeReachTiles,
                    (f, v) => f with { TradeReachTiles = v },
                    hint: "0 is any"
                )
                .Range(0, 100),
            Toggle("Change equipment while in combat", f => f.EquipInCombat, (f, v) => f with { EquipInCombat = v }),
            Toggle("Use items while in combat", f => f.UseItemsInCombat, (f, v) => f with { UseItemsInCombat = v }),
            Toggle(
                "Use teleport items while in combat",
                f => f.TeleportInCombat,
                (f, v) => f with { TeleportInCombat = v }
            ),
            Toggle("Regenerate while in combat", f => f.RegenInCombat, (f, v) => f with { RegenInCombat = v }),
            Number(
                    "Largest level gap for player combat",
                    f => f.MaxLevelDifference,
                    (f, v) => f with { MaxLevelDifference = v },
                    hint: "0 is any"
                )
                .Range(0),
            Number(
                    "Damage between players",
                    f => f.PlayerDamagePercent,
                    (f, v) => f with { PlayerDamagePercent = v },
                    FormUnit.Percent
                )
                .Range(0, 1000),
            Toggle(
                "Protect players who are talking or shopping",
                f => f.ProtectWhileBusy,
                (f, v) => f with { ProtectWhileBusy = v }
            ),
        ];

    private static NumberRuleField Number(
        string label,
        Func<FairPlayRules, int> read,
        Func<FairPlayRules, int, FairPlayRules> write,
        FormUnit unit = FormUnit.None,
        string hint = ""
    ) => new(Spec(label, read, write, unit, hint));

    private static FlagRuleField Toggle(
        string label,
        Func<FairPlayRules, bool> read,
        Func<FairPlayRules, bool, FairPlayRules> write
    ) => new(Spec(label, f => read(f) ? 1 : 0, (f, v) => write(f, Flag(v)), FormUnit.None, string.Empty));

    private static RuleSpec Spec(
        string label,
        Func<FairPlayRules, int> read,
        Func<FairPlayRules, int, FairPlayRules> write,
        FormUnit unit,
        string hint
    ) => new(label, r => read(r.FairPlay), (r, v) => r with { FairPlay = write(r.FairPlay, v) }, unit, hint);
}
