// The order of the documentation. A new page in src/content/docs is listed here.
const group = (label, slugs, collapsed = true) => ({ label, collapsed, items: slugs });

export const sidebar = [
  group(
    "Start here",
    ["guides/download", "guides/run-the-sample", "features", "roadmap", "guides/ai-assistants"],
    false,
  ),
  group("Build your world", [
    "guides/areas",
    "guides/bridges",
    "guides/free-positions",
    "guides/map-copies",
    "guides/minimap",
    "guides/map-events",
    "guides/rules-and-effects",
    "guides/graph-view",
  ]),
  group("Characters and items", [
    "guides/classes-and-levels",
    "guides/stats-and-vitals",
    "guides/equipment-categories-and-damage",
    "guides/weapons",
    "guides/crafting",
    "guides/bank",
    "guides/item-and-money-history",
  ]),
  group("Combat and magic", [
    "guides/combat",
    "guides/targets",
    "guides/spells",
    "guides/statuses",
    "guides/death-and-return",
    "guides/bosses",
  ]),
  group("Story and effects", ["guides/quests", "guides/cutscenes", "guides/visual-effects"]),
  group("Run your game", [
    "guides/phones",
    "guides/staff-roles",
    "guides/fair-play",
    "guides/backup-and-restore",
  ]),
  group("Architecture", [
    "architecture",
    "architecture/modules",
    "architecture/gameplay",
    "architecture/server",
    "architecture/networking",
    "architecture/security",
    "architecture/client",
    "architecture/content-and-editor",
    "architecture/agents",
  ]),
];
