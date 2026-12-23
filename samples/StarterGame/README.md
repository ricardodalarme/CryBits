# Starter game

A small action RPG, built only from content: a village with a trader, the wilds with spiders,
snakes and worse, and a cave with a one-eyed master at the end.

```bash
dotnet build CryBits.slnx -c Debug
dotnet run --project src/CryBits.Cli -- build samples/StarterGame --output artifacts/game
```

This writes `artifacts/game/content.cbz`. To play alone, one command starts the server it needs:

```bash
dotnet run --project src/CryBits.Client.App -- --game artifacts/game --single-player
```

The server program, the SQLite save (`artifacts/game/single-player.db`) and the loopback connection are
the same as online play. To play with other people, run the server and each client in its own terminal:

```bash
dotnet run --project src/CryBits.Server.App -- --game artifacts/game
dotnet run --project src/CryBits.Client.App -- --game artifacts/game --server 127.0.0.1:7777
```

## Adding the sample mining module

`samples/StarterGame/modules/MiningModule` is a feature built on the module API. Build its
parts, stage the DLLs and definitions in a folder, and pass that folder to
`crybits build --modules`:

```bash
dotnet build samples/StarterGame/modules/MiningModule/Mining.Shared/Mining.Shared.csproj
dotnet build samples/StarterGame/modules/MiningModule/Mining.Server/Mining.Server.csproj
dotnet build samples/StarterGame/modules/MiningModule/Mining.Client/Mining.Client.csproj
rm -rf artifacts/modules
mkdir -p artifacts/modules/definitions
cp artifacts/bin/Mining.Shared/debug/Mining.Shared.dll artifacts/modules/
cp artifacts/bin/Mining.Server/debug/Mining.Server.dll artifacts/modules/
cp artifacts/bin/Mining.Client/debug/Mining.Client.dll artifacts/modules/
cp -R samples/StarterGame/modules/MiningModule/content/definitions/mygame.ore artifacts/modules/definitions/
dotnet run --project src/CryBits.Cli -- build samples/StarterGame \
  --output artifacts/game --modules artifacts/modules
```

The server and client load `artifacts/game/modules/*.dll` at startup. In the village, stand next
to an ore node (one or two tiles east of the start) and press **E** to mine. See
`samples/StarterGame/modules/MiningModule/README.md` for details. Module components are not saved or
replicated yet (E03-06), so the mining skill resets each session.

To check the client from the command line, give it a script of mouse and keyboard input. This one
creates an account and a character and enters the world; it exits with 1 if a step does not happen:

```bash
dotnet run --project src/CryBits.Client.App -- --game artifacts/game \
  --script samples/StarterGame/scripts/register-and-play.txt
```

## The adventure

| Where | What is there | Way on |
|---|---|---|
| Clearing village | Bruno's shop (potions, weapons, armor), Tomas the elder and Lia | The road east |
| Old wilds | Slimes, spiders, snakes, red caps and bats | The cave at the end of the trail, north east |
| Cyclops cave | Bats, burning skulls and The Eye Below | The passage south leads back |

Talk with **E**. Bruno offers Trade, Ask about the ring and Goodbye. Tomas offers the
Spider patrol quest: defeat three forest spiders in the Old wilds, then return to hand it
in for experience and gold. The quest tracker stays on the HUD and **J** opens the quest
log. Lia only has a single line, which closes with Enter, E or Escape.

Classes: Knight (tough), Ninja (hits hard) and Ranger (in between). The master of the cave is meant
for two players, or one well equipped one; it drops the best weapon and the only pendant.

## Character sheets

Each sheet is 3 columns by 4 rows of equal frames. Rows face up, right, down and left, in the
order of the `Direction` values. Column 0 stands; columns 1 and 2 are steps. So the frame of a
direction and step is `(direction - 1) * 3 + column`. Frames are 16x16, and 50x50 for the cave
master; `pivotX` and `pivotY` in `assets.json` put the middle of the body on its position.

The `sheet` block in `assets.json` names the animations (`idle`, `walk`, `run`, `attack`, `cast`,
`hurt`, `death`) with 4 directions, direction-major frame indices, frame times and looping. The
demo art reuses its three columns for those clips; the engine falls back to `idle` and the nearest
direction when a clip or direction is missing, and legacy sheets without a `sheet` block still
draw.

## Tilesets

Tiles are 16x16 (`tileSize` in `rules.json`). Palette slot 0 is the blank cell, so unpainted
cells stay empty; the first cell of the first tileset is also transparent. The editor's eraser
writes the blank cell.

The water tileset is a 16-tile autotile: the editor's palette lists **Water** and paints the matching
edge or corner variant from the water tiles around the cell. Paint one cell for an isolated pool, or
drag across cells and the neighbours re-evaluate as the water grows.

Art and sound: see `ASSETS.md`.
