# Mining module

A sample feature built entirely on the module API: one shared part, one server part and one
client part.

| Project | Part | Adds |
|---|---|---|
| `Mining.Shared` | Shared by server and client | `OreDefinition`, `MiningSkill`, `OreNode`, the `Mine` command and the `Mined` event |
| `Mining.Server` | Server only | spawns ore nodes near player starts, starts players at mining level 1, mines and reports the result |
| `Mining.Client` | Client only | the `mining.level` value and the `E` key binding for `Mine` |

The module definition files live in `content/definitions/mygame.ore/`. The starter game has the
`npc.ore_node` content definition the server part uses for the visible node.

> **Not saved yet (E03-06).** `MiningSkill` and `OreNode` are module components and are not
> persisted or replicated. The visible ore node uses the starter game's ordinary NPC definition,
> so it appears through the NPC snapshot path; the mining skill starts fresh each session.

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
`artifacts/game/modules/` and its optional `definitions/` folder into
`artifacts/game/definitions/`. Then start the server and client as usual:

```bash
dotnet run --project src/CryBits.Server.App -- --game artifacts/game
dotnet run --project src/CryBits.Client.App -- --game artifacts/game --server 127.0.0.1:7777
```

Both programs load `modules/*.dll` at startup and report module warnings on stderr. The server
skips assemblies that reference the client and the client skips assemblies that reference the
simulation, so each side only loads its own part.

## Try it

A character starts with a **Knockback Hammer** in the inventory: use it to be thrown two tiles the way you
face. It is a module effect (`mygame.knockback`): `Mining.Shared` registers the kind, `Mining.Server` the
handler.


Enter the world with any character. Two ore nodes sit one and two tiles east of the village
starting spot. Stand next to one and press **E**. The chat log shows
`Mined ore (+25 experience, mining level 1).`; mine again after the short cooldown to see the
experience grow.
