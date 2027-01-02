---
name: making-decisions
description: Chooses libraries, tools and designs for CryBits from current evidence and records them in ADRs, architecture pages and the roadmap. Use when adding or upgrading a package, choosing between designs, writing or changing an ADR, or editing docs.
---

# Making decisions

## Before choosing

1. Read `$work/decisions/README.md` (`$work` is defined in `AGENTS.md`). If it is decided,
   follow it. If it was wrong, write a new ADR with the new evidence.
2. Look up the current state: official documentation, release notes, licence and open issues
   of the version you would use. Do not rely on memory.
3. Ask, in this order: can we delete the need? Does .NET already do it? Does a package we have
   do it? Only then add one.
4. For anything risky, write a small program that proves the hard part. Keep it in
   `.work/research/spikes/`.

## Accepting a package

- Released recently and works with the .NET version in `global.json`.
- Licence allows closed-source games to ship it: MIT, Apache-2.0, BSD or similar.
- Works on Windows, macOS and Linux, on x64 and Arm.
- One package per job. Its types stay behind one project where possible.
- Version in `Directory.Packages.props`; the lock files are updated in the same commit.
- An ADR when it is hard to remove.

Prefer the newest stable release. A preview needs a reason in the ADR. Upgrade in a commit of
its own, with the gates run before and after. Avalonia, Nox, Dock and the property grid move
together. SkiaSharp follows Avalonia (ADR-061).

## Writing an ADR

`$work/decisions/NNNN-short-title.md` with the next free number, and a row in the index. Commit it
in the `.work` repository:

```markdown
# ADR-NNN: The decision as a sentence

**Status:** proposed · YYYY-MM-DD

What we do.

**Why.** The reason, with evidence.

**Costs.** What gets worse, and what would make us change our mind.
```

One page at most. The orchestrator accepts ADRs (delegated by the owner on 2026-12-23)
and lists them in its report.
Never rewrite an accepted one: add a new one and mark the old one as replaced.

## Documentation

- `website/src/content/docs/architecture` describes the design. `website/src/content/docs/roadmap.md` says what works today, checked
  by using it.
- Write for a tired reader with basic English: short sentences, common words, one idea each.
- Use a Mermaid diagram for a flow or a relation, not as decoration.
- Check that links work and that code examples match the code.
- Guides are written by doing the steps on a clean computer.
