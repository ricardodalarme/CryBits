# Mining module

A sample feature built entirely on the module API: one shared part, one server part and one
client part.

| Project | Part | Adds |
|---|---|---|
| `Mining.Shared` | Shared by server and client | `OreDefinition`, `MiningSkill`, `OreNode`, the `Mine` command and the `Mined` event |
| `Mining.Server` | Server only | spawns ore nodes near player starts, starts players at mining level 1, mines and reports the result |
| `Mining.Client` | Client only | the `mining.level` value and the `E` key binding for `Mine` |

The module definition files live in `content/definitions/mygame.ore/`. The starter game has the
`npc.ore_node` content definition the server part uses for the visible node, and the ores' names in
English and Portuguese (`ore.copper.name`, `ore.iron.name`). The module's own texts are in
`content/localization/`.

`MiningSkill` is a saved module component: its level, experience and remaining cooldown live in
the character's `mygame.mining` save section and survive a restart. The cooldown is stored as
remaining ticks, not an absolute tick, so a restart never waits for a new server to catch up to an
old tick number. `SeenBy = Audience.Owner` sends the struct to the miner's own client, which
draws a badge above their head from it. `OreNode` is not saved; `OreNodeSpawnSystem` recreates the same nodes
deterministically for each zone and seed. The visible ore node uses the starter game's ordinary
NPC definition, so it appears through the NPC snapshot path.

## Add it to the starter game

```bash
dotnet build samples/StarterGame/modules/MiningModule/Mining.Shared/Mining.Shared.csproj
dotnet build samples/StarterGame/modules/MiningModule/Mining.Server/Mining.Server.csproj
dotnet build samples/StarterGame/modules/MiningModule/Mining.Client/Mining.Client.csproj

rm -rf artifacts/modules
mkdir -p artifacts/modules
cp artifacts/bin/Mining.Shared/debug/Mining.Shared.dll artifacts/modules/
cp artifacts/bin/Mining.Server/debug/Mining.Server.dll artifacts/modules/
cp artifacts/bin/Mining.Client/debug/Mining.Client.dll artifacts/modules/
cp -R samples/StarterGame/modules/MiningModule/content/. artifacts/modules/

dotnet run --project src/CryBits.Cli -- build samples/StarterGame \
  --output artifacts/game --modules artifacts/modules
```

`crybits build --modules <folder>` copies the folder's `*.dll` files into
`artifacts/game/modules/` and checks its `definitions/` and compiles them into the game bundle.
A wrong file stops the build and names the file and field. Then start the server and client as usual:

```bash
dotnet run --project src/CryBits.Server.App -- --game artifacts/game
dotnet run --project src/CryBits.Client.Desktop -- --game artifacts/game --server 127.0.0.1:7777
```

Both programs load `modules/*.dll` at startup and report module warnings on stderr. The server
skips assemblies that reference the client and the client skips assemblies that reference the
simulation, so each side only loads its own part.

## Try it

A character starts with a **Knockback Hammer** in the inventory: use it to be thrown two tiles the way you
face. It is a module effect (`mygame.knockback`): `Mining.Shared` registers the kind, `Mining.Server` the
handler.


Enter the world with any character. Two ore nodes sit one and two tiles east of the village
starting spot. Stand on or next to one (any neighbouring tile, including diagonally) and press
**E**. The chat log shows `Mined Copper ore (+25 experience, mining level 1).`; mine again after the
short cooldown to see the experience grow. **E** only picks a node up to two tiles away, and does
nothing further out; a node it picks that is not on a neighbouring tile answers `Too far away.`, and a
swing during the cooldown answers `Wait a moment before doing that again.`
