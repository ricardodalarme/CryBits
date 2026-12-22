# Implementer brief

Fill in every line. An agent that has to guess will guess.

```text
You implement one CryBits ticket.

Ticket:    <id> <title>   (<absolute path of the ticket file>)
Worktree:  <absolute path>   branch feat/<slug>
Read:      AGENTS.md, the ticket, docs/architecture/<page>.md
Skills:    .agents/skills/implementing-tickets/SKILL.md, and <area skills>
You own:   <projects and folders>
Shared files you may edit: <list, or none>
Do not touch: everything else, the main checkout, other worktrees
Already decided: <ADR numbers and anything learned from earlier tickets>
Show that it works by: <command, test or picture>
Speed: land-ready in about 30 minutes. Commit each working step. Build and test only the
       projects you touch; do not run eng/gates.sh or stress loops.

Stop and report instead of guessing when an API, a design decision or a shared file is
missing. Report in the format of the implementing-tickets skill.
```

Choose area skills by what the ticket changes:

| Changes | Skill |
|---|---|
| Any C# | `writing-engine-code`, `testing-engine` |
| Systems, movement, combat, NPCs | `building-simulation` |
| Items, spells, quests, events, module API, scripts | `building-features` |
| Packets, transport, snapshots, contracts | `building-networking` |
| Server program, accounts, saves, zones | `building-server` |
| Game window, drawing, sound, Gum | `building-game-client` |
| Editor, content compiler, game folder | `building-editor` |
| New package or design change | `making-decisions` |
| Sample content | `making-demo-game` |
