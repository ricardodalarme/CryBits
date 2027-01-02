---
title: "Working with AI assistants"
---

CryBits ships an MCP server (`crybits mcp`) so your AI assistant can inspect your project, create
content, playtest your game, or work live beside you inside the open CryBits Editor.

## Connect your assistant

Every MCP-compatible assistant starts the same local command from your CryBits checkout:

```bash
dotnet run --project src/CryBits.Cli -- mcp
```

### Claude Code and `.mcp.json`

This repository includes `.mcp.json` at the root. Open the checkout in Claude Code and approve
the `crybits` server when prompted:

```json
{
  "mcpServers": {
    "crybits": {
      "command": "dotnet",
      "args": ["run", "--project", "src/CryBits.Cli", "--", "mcp"]
    }
  }
}
```

### Claude Desktop

Open **Settings -> Developer -> Edit Config** (`claude_desktop_config.json`) and add the server,
using the absolute path to `src/CryBits.Cli/CryBits.Cli.csproj`:

```json
{
  "mcpServers": {
    "crybits": {
      "command": "dotnet",
      "args": ["run", "--project", "/path/to/CryBits/src/CryBits.Cli/CryBits.Cli.csproj", "--", "mcp"]
    }
  }
}
```

### Cursor and Windsurf

Add the same `crybits` entry to `.cursor/mcp.json` (Cursor) or `~/.codeium/windsurf/mcp_config.json`
(Windsurf), then reload MCP tools.

### VS Code (GitHub Copilot)

Add `.vscode/mcp.json` in the workspace:

```json
{
  "servers": {
    "crybits": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["run", "--project", "src/CryBits.Cli", "--", "mcp"]
    }
  }
}
```

## Work beside the assistant in the open editor

You can watch your assistant build maps and definitions in the live editor window and undo its
whole change in one step:

1. Open your game folder in **CryBits Editor**.
2. Click **Assistant** in the top toolbar to allow a local assistant to request a connection.
3. Ask your assistant to attach and build something, for example:
   *"Attach to my open editor on `samples/StarterGame` and make a cave map."*
4. Confirm the **Connect AI assistant** prompt in the editor window.
5. Watch the **Assistant activity** bar and the canvas as changes appear.
6. Click **Stop assistant** at any time to disconnect it immediately.
7. Press **Ctrl+Z** (or **Cmd+Z** / **Undo**) once to undo the assistant's entire grouped change.

## Choosing the right tool group

| Goal | Tools |
|---|---|
| Watch edits live and undo in one step | `editor_attach`, `editor_begin_group`, `editor_create_map`, `editor_paint_tiles`, `editor_click`, `editor_type` |
| Fast batch content creation on disk | `create_project`, `create_definition`, `create_map`, `paint_tiles`, `check_project` |
| Headless editor UI checks and screenshots | `editor_open_project`, `editor_snapshot`, `editor_picture` |
| Playtest rules, combat and regressions | `start_game`, `walk_to`, `attack`, `observe`, `save_recording`, `make_test` |

## Safety

- Everything stays on your computer over a local per-user pipe with a per-session secret token.
- The open editor never listens until you click **Assistant**, and every incoming connection asks
  for your confirmation before it can view or edit anything.
- Changes stay inside your open project folder, go through undo, and show up in Git.
- Exported games never include MCP or assistant code.
