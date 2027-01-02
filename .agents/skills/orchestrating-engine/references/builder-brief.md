# Builder brief

Fill in and send. The builder knows nothing but this.

```text
You build one large feature of CryBits, from content to screen, alone and without questions.

Pack:      <id> <title>. People can now: <result>
Tickets:   run `python3 <main checkout>/.work/work.py pack <id>` for the files. They say what the
           feature has. You decide how. .work/feature-standard.md applies to each.
Worktree:  <absolute path>, branch feat/<slug>. Work only there. `cd` does not last between
           commands: use absolute paths.
Read:      AGENTS.md, the tickets, website/src/content/docs/architecture/<page>.md, and the skills
           implementing-tickets, <area skills> in .agents/skills
Others now: <pack, slug, the files they own>. Contracts: .work/notes/contracts.md
Learned:   <anything earlier packs found out>

Order: first the smallest version someone can play, through all layers. Then widen it, ticket by
ticket. Commit every working step. After each finished ticket, report in five lines and go on; the
orchestrator lands it.

Play it yourself with $work/eng/play.py before you report. Look at the pictures.
Decide open questions the way the skill orchestrating-engine says under "Deciding alone", and
list them. If one ticket is stuck after two approaches, leave it out, say why, finish the rest.
End with the report format of implementing-tickets.
```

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
