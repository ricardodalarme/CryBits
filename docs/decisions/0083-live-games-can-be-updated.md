# ADR-083: Live games can be updated

**Status:** accepted · 2026-12-22

- **Content** reaches players from the game server when they connect. Only changed files are
  downloaded.
- **The program** is updated by the exported game itself, from an address the owner sets.
  Updates are signed.
- **Saves survive.** Each section of a save has a version and an upgrade step. A content item
  that is removed must name a replacement, or stay loadable until nobody owns it.
- The editor shows what a new version removes and tests it against a copy of the saves.
- A planned restart warns players, stops new logins, saves everyone and then stops.

**Why.** An online game changes for years. Losing items after an update loses players.

**Cost.** Old upgrade steps stay in the game until no save needs them.
