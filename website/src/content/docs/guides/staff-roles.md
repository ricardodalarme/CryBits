---
title: "Staff roles and rights"
---

A staff role decides what a member of staff may do, where, for how long and with what warning
players see. The owner makes the roles as content, so a game can change them in the editor without
code. Leaving the list empty keeps the built-in access levels from the account's `access` column.

## Make a role

In the editor, open **Staff roles** and add one. The fields are:

| Field | What it does | Start value |
|---|---|---|
| Name and description | Shown in the editor and in the staff login prompt | no name |
| Mark | Text before the character name, such as `[Helper]` | empty |
| Name colour | Colour of the character name while the role is active | white |
| Rights | Each command this role may run, one by one | none |
| Longest ban (hours) | Longest ban this role may issue; 0 means it cannot ban | 72 |
| Longest mute (hours) | Longest mute this role may issue; 0 means it cannot mute | 24 |
| Only on these maps | Maps where the role may act; empty means everywhere | everywhere |
| Two staff for strong actions | A ban, account reset, content reload or role change needs another member of staff to run the same command within 5 minutes | off |
| Extra login step | The character asks for a second confirmation at login | off |
| Cannot trade or drop to players | Blocks trades and drops for the character | off |
| Not in rankings | Keeps the character out of rankings (the flag is carried on the profile for ranking code) | off |

The rights are read status, kick, ban, mute, teleport, announce, save all, reload content, reset
account, development, see reports and assign roles. A command whose right is missing is refused in
words, in English or Portuguese from the game's text files, naming the right the role lacks.

For example, the sample game defines:

- **Helper** — mute and see reports, 24-hour mute limit, no trade or drop, out of rankings.
- **Moderator** — kick, mute, teleport, announce, read status and reports.
- **Guardian** — ban up to 3 days and mute up to 3 days, only on the village map, two staff members
  for a ban or other strong action, extra login step, no trade or drop, out of rankings.

## Assign a role

The host console (and any staff role with **Assign roles**) uses:

```text
assign-role <account> <role id or name>
revoke-role <account>
```

A staff member cannot grant a role with a right, longer limit, wider map scope or looser staff rule
than they hold, and cannot act on a player of an equal or higher role. Assignment is stored in the
database, so it survives a restart; the next command uses the new role without logging in again.

## Timed actions and approvals

`ban <account|character|address> [30m|12h|3d] [reason]` and `mute <player> [30m|12h|3d]` accept a
duration. A role with a finite limit defaults to that limit when no duration is typed, and refuses a
longer one with the limit in words. Bans expire and no longer block login or selection; a mute ends
itself in the chat cache and is ignored when the character logs in again. Both store the expiry in
the database.

A role with **Two staff for strong actions** returns a waiting message on the first strong command.
Another member of staff with the right runs the same command within five minutes and it executes.

## Extra login step and staff characters

A role with **Extra login step** receives a staff prompt after choosing its character. The client
shows "Press Play again to confirm staff login as …" before the content loads. A character with
**Cannot trade or drop to players** is refused trades and drops with a reason. Its profile carries
the role mark, colour and flags so the name plate and chat line show the mark and colour, and a
ranking system can skip it.

## Reports

Every active player may run `report <player> <reason>`. Reports are kept for 24 hours, with a
30-second cooldown and at most 5 per account per hour; the board keeps the newest 200 and evicts the
oldest instead of refusing everyone. Staff with **See reports** run `reports [page] [page size]` to
receive a page of the report list (default 20, at most 50) as a structured message, not only the
latest 256-byte summary. Report submissions by players are not written to the admin audit trail.

## Cost with 200 players in one place

No tick system is added. Staff roles are resolved off the tick when a staff command runs; a player
command such as report has no persistence read. The profile grows by 69 bytes per spawned player and
is sent only when the character spawns, so 200 players add about 13.8 KB to a full spawn pass and
nothing per tick. Trades and drops add one flag check per command. The report board is bounded to 200
entries and its check is constant time per report. Timed mutes are one in-memory lookup on chat.
