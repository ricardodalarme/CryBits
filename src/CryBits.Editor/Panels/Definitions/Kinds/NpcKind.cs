using CryBits.Content.Definitions.Npcs;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Screen;
using CryBits.Editor.Panels.Definitions.Side;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>NPCs.</summary>
internal static class NpcKind
{
    public static DefinitionKind Create(string group) =>
        new(typeof(NpcDefinition), group)
        {
            Layout = new FormLayout(
                new BlockLayout(
                    new SectionLayout("General", "Name", "Title", "Description"),
                    new SectionLayout("Appearance", "Sprite", "Tint")
                ),
                new BlockLayout(
                    new SectionLayout(
                        "Behavior",
                        "Behavior",
                        "Faction",
                        "Enemies",
                        "Unattackable",
                        "Boss",
                        "LootEveryKill"
                    ),
                    new SectionLayout(
                        "Movement and timing",
                        "AggroRangeTiles",
                        "MovementSpeed",
                        "LeashTiles",
                        "RespawnSeconds",
                        "Appears"
                    )
                ),
                new SectionLayout("Rules, first match wins", "StartFrom", "Rules"),
                new BlockLayout(
                    new SectionLayout("Variation", "RareVersion", "RareChancePerMille"),
                    new SectionLayout("Rewards", "Level", "ExperienceReward", "Shop", "Bank", "Station")
                ),
                new BlockLayout(
                    new SectionLayout("Stats and combat", "Stats.*", "Vitals.*"),
                    new SectionLayout("Dialogue", "Dialogue", "Conversation")
                ),
                new SectionLayout("Spells, in order", "Spells"),
                new SectionLayout("Own loot", "Drops"),
                new SectionLayout("Loot tables", "LootTables"),
                new SectionLayout("Attack", "Weapon", "Weapon.*")
            )
            {
                Tables = new Dictionary<string, TableStyle>
                {
                    ["Rules"] = new(["When", "Value", "Do", "CooldownSeconds"]),
                },
            },
            Panels = static (context, _) =>
                [
                    new PreviewPanelViewModel("Preview", (npc, content) =>
                        NpcPanels.Look(npc, content, context.AssetThumbnail)
                    ),
                    new FactsPanelViewModel("Combat summary", NpcPanels.Combat),
                    new FactsPanelViewModel("Rules in plain words", NpcPanels.Rules),
                    new LootPanelViewModel(),
                ],
            Subtitle = static (npc, _) =>
                (NpcDefinition)npc is { Boss: true } boss
                    ? FormattableString.Invariant($"Boss · level {boss.Level}")
                    : ((NpcDefinition)npc).Behavior.ToString(),
        };
}
