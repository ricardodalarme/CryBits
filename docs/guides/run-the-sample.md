# Run the sample game

This guide starts from a fresh checkout and gets you into the sample village, alone or with
another player on the same network. Every command is run from the repository root.

## What you need

- .NET 11 SDK (`global.json` pins 11.0.101 or a compatible 11.0 feature band)
- A terminal on Windows, macOS or Linux
- Git, to clone the repository

## Build the programs and the sample game

Build every program once. This writes the server, the client, the command line and the tests
into `artifacts/`.

```bash
dotnet build CryBits.slnx -c Debug
```

Compile the sample game into a game folder:

```bash
dotnet run --project src/CryBits.Cli -- build samples/StarterGame --output artifacts/game
```

That writes `artifacts/game/content.cbz`. The game's Gum interface, its images and fonts are
inside the bundle too, so the client needs nothing else beside the bundle.

## Play alone

```bash
dotnet run --project src/CryBits.Client.App -- --game artifacts/game --single-player
```

The client starts the real server program on this computer over loopback and saves to
`artifacts/game/single-player.db`. The rules, collision, combat and save format are the same
as playing online. Delete that file to start from an empty world.

On the login screen choose **Register**, create an account and a character, then press
**Play**. In the world:

| Key | Action |
|---|---|
| WASD | Walk |
| Shift | Run |
| Space | Attack |
| F | Pick up the item under you |
| E | Talk to an NPC, then choose with the arrows and Enter |
| I, G, C, P, T, O, K | Inventory, equipment, character, party, trade, options, keys |

## Play with another player on two computers

On the server computer, with the address the other player will type (here `192.168.1.20`):

```bash
dotnet run --project src/CryBits.Server.App -- --game artifacts/game --listen 0.0.0.0 --public-host 192.168.1.20 --port 7777 --database "Data Source=server.db"
```

The server needs TCP port 7778 (sign-in) and UDP port 7777 (the game) reachable. On first
start it creates a certificate in `server-data/` and prints a line like this:

```text
Players join with: CryBits.Client --game <game folder> --server 192.168.1.20:7777 --pin <fingerprint>
```

Give that line to your players through a channel you trust: the fingerprint is how their
client knows it is talking to your server. On each player's computer, copy the game folder
and run:

```bash
dotnet run --project src/CryBits.Client.App -- --game artifacts/game --server 192.168.1.20:7777 --pin <fingerprint>
```

The client remembers the fingerprint, so `--pin` is only needed once. Use `--login-port` if
you changed the sign-in port. A server with its own domain certificate is joined with
`--trust-ca` instead. A player on the server computer needs neither. What the server does
against abuse is listed in [security](../architecture/security.md#what-a-server-owner-can-expect).

## Ask an agent to play

The repository registers `crybits mcp` in `.mcp.json`. From a shell you can use the same tools
through the play helper:

```bash
python3 eng/play.py tools
python3 eng/play.py start_game '{"players": 2}'
python3 eng/play.py observe '{"player": "Alice"}'
```

`python3 eng/play.py help open_window` explains how to open the real game window and act in it.
`python3 eng/play.py stop` ends the game.

## Try the slice

1. In the village, walk to Bruno the trader, press **E** and choose **Trade**. Buy a health potion.
2. Follow the road east to the door at the right edge and walk through it to the Old wilds.
3. Fight spiders, pick up their drops, and keep fighting until Alice reaches level 2. Press **F** to pick
   up a nearby ground item and **Q** to drop one from the selected bag slot (or use the agent tools
   `pick_up` and `drop_item`). A dropped item nobody picked up before the server stops goes back into its
   owner's bag the next time they enter the game with room for it.
4. Log out and back in, or restart the server, and the character returns where it was with its
   experience, gold and bag.

## Run the checks

```bash
dotnet test CryBits.slnx -c Debug --no-build
```

## When something fails

- **The server program was not found**: run `dotnet build CryBits.slnx -c Debug` first.
- **The game folder has no bundle**: run the `build` command above; the message names the file.
- **A Gum screen names a missing image or font**: the content check names the screen and file.
- **Port 7777 is in use**: pass another `--port` to the server and the same port in `--server`.
