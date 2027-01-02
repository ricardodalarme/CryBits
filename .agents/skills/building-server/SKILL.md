---
name: building-server
description: Builds the CryBits server program, covering sessions, accounts, characters, zones, saving with EF Core on SQLite or PostgreSQL, trades, failure recovery, operations and live updates. Use when changing src/CryBits.Server*, src/CryBits.Persistence* or anything that saves player data.
---

# Building the server

Read `website/src/content/docs/architecture/server.md`. Player data is the one thing that cannot be rebuilt.

## Tick and threads

- One thread changes a zone. Everything else sends it a message.
- The tick never waits for a database, file or socket.
- Zones share no mutable state. A character is in exactly one zone, also when a warp fails.
- Work that finishes later returns as a command for a future tick and checks that the session
  still exists.

## Saving

- The tick gives an immutable snapshot to a bounded queue. A worker writes the newest one with
  a version check.
- A failed save is retried, then visible in logs and metrics. It is never dropped silently.
- A trade, or anything else that moves value between players, is one transaction. Players see
  success after the commit.
- Each module's save section has a version and an upgrade. Unknown sections are kept.
- Migrations are checked in, run on both databases, and are tested on a filled database.

## Accounts

Sign-up, login and character creation are decided by the server (ADR-082). Hash passwords with
the existing Argon2 service. Error messages do not reveal whether an account exists.

## Running it

- `game.json` and command line options with safe defaults: SQLite, no other tools.
- Shutdown: stop logins, stop commands, save everyone, stop zones, close.
- Structured logs with stable event ids. OpenTelemetry for tick time, queues, players and
  save delay. No personal data in either.

## Prove it

Test these for every change to saving or trades: crash between two steps, database down for a
minute, the same command twice, and disconnect halfway. Count the items before and after.
PostgreSQL tests use Testcontainers and need Docker. If they are skipped, say so.
