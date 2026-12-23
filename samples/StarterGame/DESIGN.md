# The Eye Below — demo design

A thirty-minute action RPG that shows what CryBits does. Small on purpose: three maps,
one module, one party instance, no new art pack.

## The hook

The Clearing village sleeps under a blind hill. Spiders have taken the east road, the
cave dead burn, and something with one eye woke up underneath. Elder Tomas has seen it
before; trader Bruno wants back what the spiders took from his grandmother. The cave is
no place to go alone.

- **Immediate:** cross the east road and quiet the spiders.
- **Session:** bring down **The Eye Below** with a friend, return to a quiet village.
- **Reward:** the only pendant and best weapon in the game.

## Places

| Place | Role | What is there | Exit |
|---|---|---|---|
| **Clearing village** 40×30 | Safe hub | Spawn (19,16). Bruno (28,10: shop, The Ring), Tomas (7,12: Spider patrol, The Eye Below), Lia (10,24: "Take a friend with you"). Ore nodes (20–21,16); auction board by Bruno. | East edge (39,14–15) → wilds |
| **Old wilds** 40×30 | Field | 4 slimes, 4 spiders, 2 snakes, 3 red caps, 2 bats; first fight ~10 steps in. | West → village; NE trail (30–31,4) → cave |
| **Cyclops cave** 40×30 *(one party instance)* | Boss instance | 3 bats, 4 burning skulls, 1 ash skull with the ring (31,22). **The Eye Below** (20,5): 450 HP, two phases. | South (19–20,29) → wilds |

Village and wilds are shared. The cave is **one copy per party**: two parties never
meet, an empty copy shuts down, skulls respawn, a party wipe resets the boss.

## The thirty minutes

Intended curve, set in `rules.json` and content files and checked by a simulated playthrough.

| Time | Beat | Target |
|---|---|---|
| 0–2 | Sign in, make a character. Bruno's shop and ring line, accept Spider patrol from Tomas, read Lia, mine an ore node (**E**). | L1, 50 g, 3 potions, party formed. |
| 2–8 | East → Old wilds. First kill in seconds (slime, two hits), loot, take a hit, kill 3 forest spiders, reach the cave mouth. | **L2 at ~3–4 min**; first upgrade bought; patrol ready. |
| 8–12 | Hand in Spider patrol, spend 3 stat points, list spare fangs on the auction board, push deeper (snakes, red caps), cast both spells, see a status. | L3; 80–140 g; first mob and player deaths. |
| 12–18 | Enter the cave. Clear bats and burning skulls, loot the **ash skull** for Bruno's ring, top up potions. | **L4**; ring in bag; party in one cave copy. |
| 18–25 | **The Eye Below.** Phase 1: club sweep, tracking Eye Beam. Phase 2 (≤225 HP): roar, faster beam, 1 s-telegraphed Ash Slam (radius 2, burn). One draws aggro, one casts and heals. | Boss dead: 150–250 g, cleaver, pendant. Solo is tight. |
| 25–30 | Warp south to the village. Hand in The Eye Below (Tomas) and The Ring (Bruno), sell, equip the pendant, log out and in. | **L5** (L6 on a full clear); everything intact. |

### Curve, spells and boss

- **Experience:** `rules.json` → `progression`: `baseExperience 60`,
  `experienceGrowthPerMille 1000` → levels 2–6 at 120 / 240 / 480 / 960 / 1920 XP, +3
  stat points each. Kill XP unchanged; quest XP 60 (exists) / 80 (ring) / 150 (eye);
  party share 100% splits kills. *Today's base 100 / growth 150 makes level 3 cost 17 XP
  more than level 2 and reaches ~L20 by the boss; retune those two values in E18-02.*
- **Gold:** 50 start + 230 quests + 150–250 boss + 60–120 loot → 400–600 a run: copper
  armor 90, iron helmet 120, boots 110, axe 150; cleaver (900), pendant (600) drop only.
- **Six spells**, two per class, MP added in `classes.json` (Knight 20, Ninja 30, Ranger
  30; 1 MP/s like HP). Knight: Shield Bash (8 MP, stun 2 s), Crushing Blow (12 MP, arc).
  Ninja: Flame Shuriken (6 MP, projectile + burn), Shadow Step (8 MP, dash). Ranger:
  Piercing Shot (6 MP, line), Venom Arrow (10 MP, projectile + poison). Spell one at
  level 1, spell two at level 3; spells get two HUD slots, items stay on 1–0.
- **Boss:** Phase 1 club sweep + Eye Beam line (14 dmg, ~4 s). Phase 2 +25% speed, beam
  ~2.5 s, Ash Slam (22 dmg + burn 3 s). No summons.
- **Statuses:** Stun, Burn, Poison (integer ticks); potions do not cleanse, positioning
  is the counterplay.
- **Time:** with E15-09, 24-minute day from 18:30 so dusk falls on the cave road; no
  weather. Fallback: static light (wilds 0.75, cave 0.35, player glow).

## Every roadmap player feature

"Today" = in `new-architecture` or a review lane; "Planned" = dependency of
E18-02/03/04.

| Feature (priority) | Moment in the demo | Status |
|---|---|---|
| Log in, enter world (P0) | 0:00 spawn; reconnect after the boss | Today |
| Create account / character (P0) | Register screen; three classes with real stat and weapon differences | Today |
| See the map (P0) | Three maps, camera, cave dark | Today (light planned) |
| Walk with prediction (P0) | Village road → wilds → cave trail; Shift runs | Today |
| Animate, own look (P0/P1) | Idle/walk/run/attack/cast/hurt/death; copper → iron armor shows | Today |
| Effects, particles (P1) | Spell impacts, burn/poison ticks, beam/slam telegraphs, level-up, hit flash | Planned E15-05/06 |
| Music, light, weather, day/night (P1/P2) | Village theme, cave dark, dusk run, no weather | Planned E15-08/09 |
| Fight (P0) | 2:00 first slime; arc attack, aggro, chase, death | Today |
| XP and levels (P0) | L2 at ~3–4 min; **C** spends 3 points; level-up sound and flash | Today (curve retune) |
| Loot, inventory, equipment (P0/P1) | **F** pick up, **I** drag/split, **G** equip, bind potion, press **1** | Today |
| Shops (P0) | Bruno buys fangs, sells potions and armor via dialogue | Today |
| Warps (P0) | Village east edge, wilds NE trail, cave south passage | Today (cave copy planned E09-04) |
| Chat, party, trade (P1) | **P** party after Lia's hint, shared kill XP, **T** trade a potion before the boss | Today |
| Reconnect, keep progress (P0) | Log out/in and server restart keep bag, gold, XP, gear, quests | Today (update test E16-05) |
| NPC patrols, skills, boss phases (P1) | Bats patrol the trail; skull fire; boss phases 1 → 2; respawns | Partial; phases planned E07-14 |
| Spells, status effects (P1) | Six spells, three statuses, MP bar; ring run proves a real cast | Planned E07-05/06/07 |
| Quests, map events, dialogue (P1) | Three quests, tracker + **J** log; Tomas branches by quest state, Bruno's ring branch; cave-entry rumble and boss-death events | Quest/dialogue today; events planned E07-09 |
| Crafting, gathering (P2) | Mining module (**E** on ore); smith 3 copper ore + 25 g → tempered edge (+2 strength, session) in a forge window | Mining today (session-only); rest planned E18-03 |
| Auction house (P2) | Bruno's notice board: list spare fangs, buy the partner's potion — optional one-minute beat | Planned E07-16 |
| Guilds, bank, friends, mail (P3) | **Not included.** No guild tab, bank, friend list or mailbox | — |

**For game makers:** edit any definition form (today); map music, light and tile size
(planned E08-13/E15-01); Gum restyle (E18-02); editor animations and effects (E15-04/07);
**Play** (E08-04); MCP build/test tools (today); mining/smithing from published packages,
not `src/` (E18-03); one forge script (E12-02); export, update, clean-computer play
(E18-05); folder as template (E11-02).

## Art and sound

36 images, 10 audio files, one Gum project — all reused. Art and sound come only from
the **Ninja Adventure Asset Pack** by Pixel-boy and AAA, CC0 1.0
(https://pixel-boy.itch.io/ninja-adventure-asset-pack; licence in
`LICENSE-NinjaAdventure.txt`; archive SHA-256 `ef3c0abc…2d1eb`). No RPG Maker or
commercial art. Each addition goes in `ASSETS.md` and `tools/convert_assets.py`.

| Need | Files | Source |
|---|---|---|
| Quest item | `icons/ring.png` | Same pack, `Items/Equipment/Jewelry` |
| Ore, smithing | `icons/copper-ore.png`, `icons/iron-ore.png`; edge reuses `short-sword.png` | Same pack, `Items/Resource` |
| Effects | `textures/fx.png`, 4×4 16 px cells: slash, impact, fire, poison, heal, level-up, beam, slam dust | Generated in `convert_assets.py`, project-owned CC0 (like `tiles-water.png`) |
| Cave music | `audio/music-cave.wav`, 40 s loop | Same pack `Audio/Musics` |
| Sounds | `audio/cast.wav`, `audio/roar.wav`, `audio/quest.wav` | Same pack `Audio/Sounds`, `Audio/Jingles` |
| Interface | None; restyle existing Gum screens and Liberation Sans (OFL) | E18-02 |

Telegraphs use primitives plus `fx.png`. New strings go in `en.json` and `pt-BR.json`.

## Engine reality check

Today: accounts and characters, free movement and prediction, animations, looks and
visible equipment, shops, inventory/equipment/hotbar, item effects, quests, dialogue,
party, trade, settings, the module API with the shipped `MiningModule` (command, event,
custom effect, client value), warps across maps and zones.

Assumptions to hold or turn into tickets on E18-02/03/04:

1. **Cave party instance (E09-04):** per-party copies, empty-instance shutdown and limits
   are not built. The cave is shared until then: the 30 minutes work, the
   two-parties-never-meet check does not.
2. **Spells, statuses, projectiles (E07-05/06/07), boss phases (E07-14), map events
   (E07-09):** not built; E18-02 depends on all of them and has no fallback.
3. **Module persistence (E03-06):** mining level and ore nodes are not saved. Smithing
   is session-only; the README says so.
4. **Auction house (E07-16):** P2 and an E18-04 dependency; the board beat is optional to
   the story, required for that dependency set.
5. **Day/night and light (E15-08/09):** stored but unused; the boss, snares and path
   stay readable under flat light.
6. **Class MP is 0 today** and `cast` has no replicated trigger; E18-02 adds both.
7. **`rules.json` curve retune** above is required; all other numbers are already in
   content.

## Finish line for E18-04

Two clean accounts, one recorded run, start → finish; every beat seen in the client or
recording; repeated on Windows, macOS and Linux.

- [ ] **Start** — register, log in, create two characters of different classes; both
  spawn at (19,16), see each other; no errors in either log.
- [ ] **Village (0–4 min)** — both open Bruno's shop and buy/sell; both accept Spider
  patrol (0/3); both mine with **E**; party formed; a trade each way matches; notice
  board lists and sells one item (E07-16).
- [ ] **Field (4–14 min)** — walk/run to Old wilds; first kill, loot, XP, L2, stat point
  spent; patrol 3/3 ready; both spells cast, one status on a mob; ring from the ash skull.
- [ ] **Cave instance (14–22 min)** — party enters one copy; a second party gets another
  and cannot see them; boss crosses the 50% phase change and drops cleaver, pendant,
  gold; a wipe resets the boss cleanly.
- [ ] **Return (22–30 min)** — hand in The Eye Below and The Ring; both show done; ring
  consumed, rewards granted once; pendant equipped; gold, XP, level, items match the
  tally exactly (no loss, no double).
- [ ] **Durability** — repeat with 150 ms delay and 5% loss; restart the server mid-fight;
  push a content update between sessions; log out/in: same map, level, XP, gold, bag,
  gear, hotbar, quests.
- [ ] **Scale and feel** — 100 simulated players in the village for 10 minutes within
  E09-03 budgets; every screen and effect captured; **owner plays with a friend and
  writes down what is not fun**; every issue ticketed, none P0 or P1.
