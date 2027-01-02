---
title: "AI agents"
---

An AI agent can make a game, use the editor and play the result. "Make a cave with three
goblins and test it" should work. Engine contributors use the same tools for testing.

> `dotnet run --project src/CryBits.Cli -- mcp` serves the make, edit and play tools
> (`.mcp.json` registers it). The editor tools run the real editor headless in its own process.
> See [ADR-084](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0084-ai-agents-use-crybits-through-one-mcp-server.md).

```mermaid
flowchart LR
    agent["AI agent"] <-->|MCP| mcp["crybits mcp"]
    mcp --> make["Make<br/>content and checks"]
    mcp --> edit["Edit<br/>editor without a window"]
    mcp --> play["Play<br/>dev server and players"]
    make --> folder[("Game folder")]
    edit --> folder
    folder --> play
    play -->|"state, pictures, replay"| mcp
```

## Which tools to use

| Goal | Tools |
|---|---|
| Create or change content | Make |
| Find out whether the editor is usable | Edit |
| Find out whether the game works | Play |

Changing content through **Make** is fast and exact. **Edit** is slower and is for testing the
editor itself, the way a person would use it.

## Playing

```mermaid
sequenceDiagram
    participant A as Agent
    participant S as Dev server
    participant P as Player 1
    A->>S: start with seed 7, paused
    A->>P: walk to the goblin and attack
    A->>S: step 60 ticks
    S-->>A: goblin 12 of 30 health, player at the door
    A->>S: save recording
    Note over A,S: The recording becomes an automated test
```

- Agents read state as text. Pictures are for checking how it looks.
- Agents can wait for something to happen instead of guessing a time.
- Several players can act at once, which people find hard to test alone.
- A recording holds the content version, seed and commands. Replaying it gives the same
  result.

## Recording and tests

A development server writes down what its simulation receives: who entered with which saved
state, every command frame with the tick that took it, who left, and hashes of the state.

| Tool | Does |
|---|---|
| `save_recording` | Keeps the running game, with optional checks |
| `replay` | Runs it again on a server inside the tools, tick by tick, and compares the hashes |
| `make_test` | Saves it under `tests/CryBits.Cli.Tests/Recordings/` |

A check is `Name has text` or `Name lacks text`, matched against what that player observes. Write
checks for the **correct** behaviour: the test fails while the bug is there and passes when it is
fixed. The tests compare checks, not hashes, because a fix changes the state.

A recording starts at `start_game` or `set_seed`. It does not hold server restarts or kills,
operator commands, or anything that depends on how fast the database answered, so a bug that needs
one of those cannot be replayed yet.

## The real window

Headless players prove rules; only the window shows what a person sees. After `start_game`,
`open_window` opens the real client (with a player, or at the login screen), `use_window`
acts in it with mouse and keyboard, and `close_window` closes it. It needs a display.

Every answer holds what an agent needs to decide the next step:

- every visible widget with the name to click, its text and its rectangle,
- nearby characters and items, relative to the player,
- layout problems: widgets off screen, outside their window or over each other,
- a picture.

The problem list is a hint, not the verdict. It does not see clipped or wrapped text, or
anything drawn in the world, so look at the picture too.

The client takes these commands only with `--agent stdio`, from the program that started it.

## Making screens testable

- Every control an agent or test uses has a stable name and a readable label. Screen readers
  benefit too.
- Maps are drawn, not made of controls, so map tools use tile positions.
- Interface widgets in the game report their name, text and state.
- Actions return what changed, so an agent does not need a new picture each time.

## Safety

- Everything stays on the maker's computer and inside the project folder.
- Changes go through undo, and Git shows them.
- An exported game does not contain these tools.
