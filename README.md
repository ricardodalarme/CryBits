<p align="center">
  <img src="https://camo.githubusercontent.com/28b7bc2cc8b19a661d442f25e2cc538071c2057b/687474703a2f2f696d673931302e696d616765736861636b2e75732f696d673931302f383237332f6b526d3561732e706e67">
</p>

CryBits is an open source engine for making your own 2D online RPG, written in C#. It aims to give you what RPG Maker gives you (maps, items, NPCs, classes, quests, events and editors), with a server that players connect to.

> **In development, before 1.0.** The sample game can be played alone or online, but expect missing features and breaking changes. See [what works today](docs/roadmap.md), [every feature and its state](docs/features.md) and [how it is designed](docs/architecture/README.md). The original engine is kept in Git history under the `legacy-final` tag.

[![Build Status](https://github.com/ricardodalarme/CryBits/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/ricardodalarme/CryBits/actions/workflows/build.yml) [![CodeFactor](https://www.codefactor.io/repository/github/ricardodalarme/crybits/badge)](https://www.codefactor.io/repository/github/ricardodalarme/crybits) [![Discord](https://img.shields.io/discord/699374914905571408?color=%237289DA&label=Discord&logoColor=white)](https://discord.gg/zuB9vhU)

<p align="center">
  <img src="docs/images/game.png" alt="The sample village in the game window" width="800">
</p>

## Try the sample game

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) and Git. From the repository root:

```bash
dotnet build CryBits.slnx -c Debug
dotnet run --project src/CryBits.Cli -- build samples/StarterGame --output artifacts/game
dotnet run --project src/CryBits.Client.App -- --game artifacts/game --single-player
```

Choose **Register**, create a character and press **Play**. [Run the sample game](docs/guides/run-the-sample.md) has the keys and how to play with other people.

## Make your own game

Open a game folder in the editor, starting with the sample:

```bash
dotnet run --project src/CryBits.Editor
```

A game is a folder of plain files; see [`samples/StarterGame`](samples/StarterGame/README.md). The [documentation](docs/README.md) has guides for combat, spells, quests, map events, effects, bosses and more. AI assistants can make and play a game too: see [the guide](docs/guides/ai-assistants.md).

## What is in the repository

| Folder | What it holds |
|---|---|
| `src/` | The engine: server, client, editor and command line |
| `tests/` | Tests for every project, plus end-to-end and architecture tests |
| `samples/` | The sample game |
| `docs/` | Architecture, decisions, guides and roadmap |

## Contributing

Pull requests are very welcome. Please open an issue first to discuss larger changes. The rules for code are in [AGENTS.md](AGENTS.md), and `./eng/gates.sh` builds and runs every test.

You can also help the project by donating.

[![Donate](https://www.paypalobjects.com/en_US/i/btn/btn_donate_LG.gif)](https://www.paypal.com/cgi-bin/webscr?cmd=_s-xclick&hosted_button_id=8X5BJ9BRRALQE&source=url)

## Support

Ask on [Discord](https://discord.gg/zuB9vhU), open an issue or send me an [email](mailto:ricardoweasley@hotmail.com).

## Licence

[MIT](LICENSE). The sample game's art has [its own licence](samples/StarterGame/LICENSE-NinjaAdventure.txt).
