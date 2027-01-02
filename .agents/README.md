# Agent instructions

Shared by every AI coding agent. [`AGENTS.md`](../AGENTS.md) holds the binding rules. Skills hold
the know-how and are read only when a task needs them.

```text
.agents/skills/<name>/SKILL.md       when to use it, and how
.agents/skills/<name>/references/    details, read when needed
.agents/skills/<name>/scripts/       commands to run
```

## Setup

Codex, OpenCode, Cursor, Gemini CLI and GitHub Copilot read `.agents/skills`. Claude Code reads
`.claude/skills`, so link it once. Git ignores the link:

```bash
mkdir -p .claude && ln -s ../.agents/skills .claude/skills
```

`lane-new.sh` makes the same link in new worktrees when the main checkout has it. On Windows,
create the link with Developer Mode on. An agent that reads neither folder can open the files
listed in `AGENTS.md`.

Do not add instructions to a folder that belongs to one tool.

## Changing a skill

- Add only what an agent got wrong or could not find out. Remove what became obvious.
- One place per fact: rules in `AGENTS.md`, design in `website/src/content/docs/architecture`, method here.
- The description says what the skill does and when to use it, in the third person.
- Keep `SKILL.md` short and link directly to its references.
- Then run `python3 .agents/check_skills.py`, and try the skill on a real ticket.
