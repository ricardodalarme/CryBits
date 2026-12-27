# Features

Everything CryBits should offer to someone making a 2D online RPG. The [roadmap](roadmap.md)
gives the order. Last checked against the code on 2026-12-25.

- **Works**: usable in a running game.
- **Parts**: some of it is usable.
- **None**: not usable yet.

Every feature is optional, can be made in the editor without code, has a default window that a
maker can restyle, and works with mouse, keyboard and controller. The server decides, and a
lost connection never copies or loses anything.

M5 to M10 are the milestones in the roadmap.

## Rules for any RPG

| Feature | What it offers | Now | When |
|---|---|---|---|
| Stats and vitals | The game's own stats, health-like bars, regeneration, points to spend | Parts | M6 |
| Slots, categories, damage types | Two rings, fire damage, resistances, rarities | Parts | M6 |
| Formulas | Damage, growth and prices without code, with a test box and graph | Parts | M6 |
| Conditions | One list for items, doors, shops, quests and events; says why it failed | Parts | M6 |
| Variables | Switches, numbers and text per character, account, party, guild or world | Parts | M6 |
| Effects | One list of things that can happen, used by every feature | Parts | M6 |
| Classes and levels | Growth per class, class changes, experience table, rewards | Parts | M6 |

## Items

| Feature | What it offers | Now | When |
|---|---|---|---|
| Items | Requirements, cooldowns, binding, charges, limits, clear tooltips | Parts | M6 |
| Items with own data | Bonuses, durability, maker's name, a unique id that stops copies | None | M6 |
| Loot tables | Nested, conditional, bad-luck protection, "roll 10,000 times" | Parts | M6 |
| Ground items | Loot belongs to who earned it, filters, take all | Parts | M5 |
| Equipment | Sets, two hands, shields, effects on hit, costumes, saved sets | Parts | M6 |
| Bags | Size by game, bags as items, sort, search, lock | Parts | M6 |
| Shops and currencies | Several currencies, stock, limits, sales, buy back | Parts | M6 |
| Durability, upgrades, sockets | Repair, +1 to +N, gems, re-roll | None | M7 |

## Combat and magic

| Feature | What it offers | Now | When |
|---|---|---|---|
| Weapons | Own reach, speed, shape, ammunition, attack series | Parts | M6 |
| Damage | Dodge, block, resistance, shields, combat log | Parts | M6 |
| Targets | Target window, next enemy, party keys, free aim | Parts | M6 |
| Combat state | No logging out or warping in a fight | Parts | M5 |
| Death | Costs per map, graves, revive, respawn choice | Parts | M6 |
| Fighting between players | Safe, normal, free and arena places; protection for beginners | Parts | M5 |
| Murderers, duels, arenas | Guilt, bounties, queues, ratings, seasons | None | M8 |
| Spells | Cast, channel, cooldown, targets, areas; also used by NPCs | Parts | M6 |
| Spell book and hotbar | Learn, rank up, several hotbar pages | Parts | M6 |
| Status effects | Poison to stun, stacking rules, resistance, icons | Parts | M6 |
| Projectiles | Arrows, homing, bouncing, piercing, hooks | Parts | M6 |
| Areas, traps, summons | Warnings, auras, totems, fighting creatures | None | M7 |
| Skill trees | Drawn by the maker, builds, reset | None | M7 |

## NPCs and monsters

| Feature | What it offers | Now | When |
|---|---|---|---|
| NPCs | Stats by level, spells, rare versions, looks, sounds | Parts | M6 |
| Behaviour | A readable list of "when this, do that" | Parts | M7 |
| Routes and daily life | Patrols, homes, opening hours, going back when pulled away | None | M7 |
| Threat | Tanks, taunt, group help | None | M7 |
| Factions | Friends and enemies, reputation, NPCs that fight each other | Parts | M7 |
| Spawns | Areas, groups, rare ones, by time and weather | Parts | M7 |
| Bosses | Phases, warnings, rewards for everyone who helped | Parts | M7 |
| Raids | World events in stages that grow with the players | None | M8 |
| Pets, companions, mounts | Tame, ride, take along | None | Later |

## Story and goals

| Feature | What it offers | Now | When |
|---|---|---|---|
| Map events | Pages, triggers and commands, safe for many players | Parts | M6 |
| Event commands | Talk, flow, player, world, look and sound, windows | Parts | M6 |
| Shared events | On login, level up, kill; own chat commands | Parts | M6 |
| Dialogue | Portraits, any condition, values in text, tree view | Parts | M6 |
| Ready-made objects | Door, chest, lever, sign: place and fill in | None | M6 |
| Event editor | Sentences, search, problems at the line, run from here | Parts | M6 |
| Event debugging | Why is this page not active | None | M9 |
| Cutscenes | Camera, actors, skip by vote | Parts | M7 |
| Quests | Many kinds of goals, steps, choices, time limits, group quests | Parts | M6 |
| Log and tracker | Marks above NPCs, arrows, chapters | Parts | M6 |
| Repeatable quests | Daily, weekly, boards | Parts | M7 |
| Achievements | Monster book, titles, rankings | None | M8 |

## World, look and sound

| Feature | What it offers | Now | When |
|---|---|---|---|
| Map settings | Rules, entry, music, light and weather per map | Parts | M6 |
| Areas | Safe square, lava, inn, "reach this place" | None | M6 |
| Dungeons | Own copy per party, difficulty, resets, reconnect | Parts | M7 |
| Minimap and world map | Marks, fog, fast travel | Parts | M7 |
| Bridges and floors | Walk over and under | Parts | M8 |
| Joined maps, houses | No loading at borders; own home | None | Later |
| Effects and particles | Fire, sparks, magic, with an editor | Parts | M6 |
| Light | Torches, dark caves, walls that stop light | Parts | M7 |
| Weather and fog | Rain to sandstorm, can change play | Parts | M7 |
| Clock | Day, night, seasons | Parts | M7 |
| Music and sound | By area, combat and ground; own sounds everywhere | Parts | M7 |

## Crafting, community and economy

| Feature | What it offers | Now | When |
|---|---|---|---|
| Recipes | Chances, quality, discovery, crafting places | None | M7 |
| Gathering | Trees, ore, fishing | Parts | M7 |
| Professions | Levels, orders from other players | None | M7 |
| Chat | Own channels, item links, tabs, filters | Parts | M8 |
| Party | Loot votes, roles, ready check, raid groups | Parts | M7 |
| Friends and ignore | Notes, privacy, works everywhere | None | M8 |
| Guilds | Ranks, bank, levels, wars, calendar | None | M8 |
| Emotes, profile, group finder | Gestures, inspect, find a dungeon group | Parts | M8 |
| Bank | Character, account and guild | None | M8 |
| Trade | Several currencies, warning on changes | Parts | M8 |
| Auction house | Offers, bids, wanted list; collected at the auction house | None | M8 |

## Running a live game

| Feature | What it offers | Now | When |
|---|---|---|---|
| Encrypted traffic | Safe login and play over the internet | Parts | M5 |
| Item and money history | Find and undo copies and theft | Works | M5 |
| Backup and restore | Automatic, checked, one character or everything | Works | M5 |
| Calendar | Daily reset, double experience weekend | None | M7 |
| Staff tools | Own roles, help window, reports, bot marks | Parts | M8 |
| Web page for owners | Players, reports, restart, from a phone | None | M8 |
| Server list and queue | News, favourites, messages to other services | None | M8 |
| A player's own data | Export, delete, time limits | Parts | M8 |

## Comfort for players

| Feature | What it offers | Now | When |
|---|---|---|---|
| First steps | Hints at the right moment, help book | None | M9 |
| Accessibility | Text size, colours, motion, one hand | Parts | M9 |
| Controller | Everything without a keyboard | Parts | M9 |
| Languages | Plural, own fonts, server texts per player | Parts | M9 |
| Start screens | The maker's own look and character creation | Parts | M9 |
| Alone or with friends | Saved games, invite with a code | None | M9 |

## Comfort for game makers

| Feature | What it offers | Now | When |
|---|---|---|---|
| Play button | Start anywhere as any test character, up to four players | Parts | M9 |
| Library of ready content | Spells, monsters, quests and events to copy | None | M9 |
| New game | Five kinds of start and a guided tour | None | M9 |
| Map editor | Stamps, scatter, layers, large maps, start help | Parts | M9 |
| Many definitions | Folders, table view, change many, inherit | Parts | M9 |
| Finding mistakes | Unreachable places, endless money, dead ends | Parts | M9 |
| Balance laboratory | Fight 1,000 times, simulate the whole path | None | M9 |
| Scripts | Small C# scripts with examples, inside the editor | Parts | M6, M9 |
| Teams | History and joining changes, without knowing Git | None | M9 |
| Add-ons | Install and share features | None | M9 |
| Interface looks | Two finished looks, own windows | Parts | M9 |
| Download, export, update | No .NET needed; packages for players and server | None | M9 |
| Guides | One page per feature, reference made from code | None | M9 |
| AI agents | Make, play and check a game through one tool | Works | |

## Left out on purpose

| Idea | Why |
|---|---|
| In-game mail | Not wanted. Auction results wait at the auction house |
| Importers for other editors | Making everything in the CryBits editor is enough |
| Browser and phone versions | Large work; look again after 1.0 |
| Turn-based battles | A second combat system; a module can add it |
| Voice chat | Other programs do it better |
| Real-money shop | Law and support differ by country |
