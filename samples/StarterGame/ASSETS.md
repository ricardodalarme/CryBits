# Starter game art

All art is by Kenney (https://kenney.nl) under Creative Commons Zero (CC0 1.0,
http://creativecommons.org/publicdomain/zero/1.0/). It is free for any use and needs no
credit. The files were made from two packs, downloaded from OpenGameArt:

| Pack | Source | SHA-256 of the archive |
|---|---|---|
| Tiny Town 1.1 | https://opengameart.org/content/tiny-town (`kenney_tiny-town.zip`) | `9768692dccff1d706408a5aedd6ca4f6cd1409506cbc84cb2f862919764be977` |
| Tiny Dungeon 1.0 | https://opengameart.org/content/tiny-dungeon (`kenney_tinydungeon.zip`) | `c109438ab06f65fd80f9b2686a4cf9c7c11dc64444b47333ec71d602f8bb5fc7` |

Changes made: 16 px tiles scaled to 32 px without smoothing, arranged into 8x8 sheets and
placed over grass or stone. The character sheets add walking, back and side frames drawn from
each single front-facing tile.

## Files

Numbers are tile numbers in the pack's `Tilemap/tilemap_packed.png`, counted left to right.

| File | Made from |
|---|---|
| `assets/textures/tiles-nature.png` | Tiny Town 0-5, 12-17, 24-29, 36-38, 43-46, 59, 80-83 |
| `assets/textures/tiles-buildings.png` | Tiny Town 48-55, 60-66, 72, 73, 75-77, 79, 84, 85, 88, 89, 92, 96-98, 104, 107-110, 120-122; Tiny Dungeon 6, 18, 40, 63-66, 74, 89 |
| `assets/sprites/hero-male.png` | Tiny Dungeon 85 |
| `assets/sprites/hero-female.png` | Tiny Dungeon 99 |
| `assets/sprites/shopkeeper.png` | Tiny Dungeon 86 |
| `assets/sprites/spider.png` | Tiny Dungeon 122 |
| `assets/icons/gold.png` | Drawn for this repository (CC0) |
| `assets/icons/health-potion.png` | Tiny Dungeon 115 |
| `assets/icons/mana-potion.png` | Tiny Dungeon 116 |
| `assets/icons/short-sword.png` | Tiny Dungeon 104 |
| `assets/icons/iron-shield.png` | Tiny Dungeon 102 |
| `assets/icons/woodsman-axe.png` | Tiny Dungeon 118 |
| `assets/icons/spider-fang.png` | Tiny Dungeon 105 |

## Sound and music

Every file in `audio/` is original, written by `audio/make_sounds.py`, and released under CC0 1.0.
Change a sound by editing the script and running it, or replace the `.wav` file with your own.
The client plays them by file name: `click`, `swing`, `hit`, `hurt`, `kill`, `pickup`, `coin`,
`levelup`, `death`, and `music`, which loops. A game folder's own `audio/` replaces these.
