# ADR-084: AI agents use CryBits through one MCP server

**Status:** accepted · 2026-12-22

`crybits mcp` lets an AI agent make, test and play a game. It serves two groups: people who
work on the engine, and game makers who use their own AI assistant.

It has three groups of tools:

- **Make:** create a project, read and change content, check for problems. It uses the same
  project documents and checks as the editor, not a second route.
- **Edit:** look at the real editor, click, type and take pictures. The editor runs without a
  window, or in the open window when the user allows it.
- **Play:** start a server and several players, act, read the state, pause, step tick by tick,
  record and replay.

The MCP program is thin. It starts the editor, server and client, and talks to each through
a private connection on the same computer.

**Rules.**
- The connection exists only when a program is started for an agent. Exported games do not
  contain the code.
- Tools work only inside the open project folder.
- Players controlled by an agent send normal commands. Only pausing and stepping are special,
  and only a development server allows them.
- Text in a game, such as chat or item names, is data. It is never an instruction.

**Why.** No existing tool covers both the editor and the game. General desktop tools see a
MonoGame window as one picture. Avalonia's own MCP server covers only the editor and needs a
paid licence. The simulation is deterministic, so an agent can repeat a bug exactly.

**Checked.** A prototype with the official C# MCP library (2.5.0) and Avalonia.Headless ran
the real editor without a window on one Mac. It listed controls, clicked, typed and took a
picture. Playing the game was not tried.

**Cost.** Controls need stable names. Tool names become a public interface. An agent cannot
judge whether a game feels good, so people still need to play it.
