---
name: reviewing-changes
description: Reviews a CryBits lane or diff against its ticket, architecture boundaries, determinism, data safety, security and usability, and returns findings with a verdict. Use when reviewing a lane, a pull request or your own change before integration.
---

# Reviewing changes

Review in a fresh context. Read the ticket and the whole diff, then run things. Do not edit.

```bash
base="$(cat "$work/eng/integration-branch")"
git log --oneline "$base"..HEAD && git diff "$base"...HEAD
bash .agents/skills/committing-changes/scripts/check_commits.sh
dotnet csharpier check .
$work/eng/play.py tools      # use the feature; landing runs all tests
```

## In this order

1. **Does it do the ticket?** Try each "Accept when" yourself.
2. **Can someone reach it** from a running program?
3. **Can it lose or duplicate** items, gold, experience or saves?
4. **Can a player cheat or crash it?** Assume every client is hostile.
5. **Is it deterministic?** Order, integers, seeds, clock.
6. **Does it cross a boundary?** See [references/project-layers.md](references/project-layers.md).
7. **Is it the simplest version?** Look for unused options, a second way to do the same thing,
   old code left behind, and names a game maker would not understand.
8. **Would the tests fail** if the feature broke? Break it and see.
9. **Is it fast enough** on hot paths: allocations, scans of every entity, work per frame?

## Severity

- **BLOCKER:** wrong behaviour, lost data, security hole, crossed boundary, broken
  determinism, weakened test, failing gates, or an unmet acceptance item.
- **WARNING:** will cost time later. Fix now or write a ticket.
- **NOTE:** a preference. The author decides.

Give evidence for each finding: a failing input, a command, or a file and line. Do not report a
guess as a fact.

## Result

```text
RESULT: PASS | FAIL    <ticket>, <commits>
BLOCKER  file:line  problem, how it fails, what fixes it
WARNING  file:line  ...
NOTE     file:line  ...
Tried:   what you ran and saw
Not checked: ...
```

Saying "no findings" is fine. After a fix, review the blockers and what the fix touched.
