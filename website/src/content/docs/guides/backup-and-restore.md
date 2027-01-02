---
title: "Backup and restore"
---

A backup is one file (`.cbbackup`) holding the database, the compiled game folder, and a manifest that
records the engine version, database schema, game fingerprint and a SHA-256 checksum of every file. Every
backup is read back and verified before it is kept. A password encrypts the whole package with AES-256-GCM
over a PBKDF2-derived key.

The commands below run the CLI from a checkout with `dotnet run --project src/CryBits.Cli -- <command> ...`.
After building the CLI once, `artifacts/bin/CryBits.Cli/debug/crybits <command> ...` is the same tool.

## Take a backup

```bash
dotnet run --project src/CryBits.Cli -- backup --game artifacts/game --database "Data Source=crybits.db" --to backups
```

- `--provider sqlite|postgres` picks the provider; it is inferred from the connection string when omitted.
- `--keep N` keeps the newest `N` backups in `--to` and removes older ones (default 10).
- `--copy-to <folder>` writes an identical copy to a second folder, for another disk or computer.
- `--password <password>` protects the backup. Prefer `CRYBITS_BACKUP_PASSWORD` in the environment so
  the password does not appear in the shell history.
- `--json` emits one line for scripts.

SQLite is copied with `VACUUM INTO`, which is a consistent snapshot of a live database. PostgreSQL is
dumped with `pg_dump --format=plain`; the `pg_dump` and `psql` programs must be on `PATH`. For a large
PostgreSQL game, follow the database's own backup guide (continuous archiving or a managed snapshot)
instead of the plain dump.

## Automatic backups while the server runs

The server backs up by default every six hours and keeps the newest ten beside a SQLite database. Configure
it in the game's `appsettings.json` under `Server:Backup`:

```json
{
  "Server": {
    "Backup": {
      "Enabled": true,
      "IntervalHours": 6,
      "Keep": 10,
      "Folder": "backups",
      "CopyTo": "",
      "Password": ""
    }
  }
}
```

Set `Enabled` to `false` to switch automatic backups off completely. The server also takes a backup before
it starts with a new engine version or changed game folder, and `dotnet CryBits.Server.App.dll --migrate`
backs up before applying migrations whenever the database has data. If that pre-migration backup cannot be
written, the migration stops.

The last backup and its problems appear in `/health` (the `backup` object with `lastAt`, `bytes`, `path`
and `problem`), in the health check data, and in the server log. A failed backup degrades the health verdict
and keeps the previous successful backup visible.

## Restore

Warning: restoring replaces data. Stop the server before restoring over its live database or game folder;
a running server holds the old records in memory and continues saving them over the restored copy. The
command always prints what is lost first and changes nothing until `--force` is given.

Restore into a new folder (a test server):

```bash
dotnet run --project src/CryBits.Cli -- restore backups/backup-....cbbackup --to test-server
```

The folder receives `database/crybits.db` (or `database/crybits.sql` for PostgreSQL) and `game/`.

Restore over the live database:

```bash
dotnet run --project src/CryBits.Cli -- restore backups/backup-....cbbackup --database "Data Source=crybits.db" --game artifacts/game
```

Without `--force` the command prints the warning and exits with code 2. With `--force` the SQLite database
is replaced atomically and the previous file is kept as `<database>.before-restore-<ticks>`; the game folder
files in the backup are copied over the target folder. For PostgreSQL the plain dump is applied with
`psql --set ON_ERROR_STOP=1`.

Restore one character from an older moment:

```bash
dotnet run --project src/CryBits.Cli -- restore backups/backup-....cbbackup --character Aria --database "Data Source=crybits.db"
dotnet run --project src/CryBits.Cli -- restore backups/backup-....cbbackup --character Aria --database "Data Source=crybits.db" --force
```

The first command compares the character in the backup with the current row (level, experience, played
time, inventory, equipment, zone, map) and prints what would be lost. It changes nothing and exits with
code 2. `--force` writes the older copy as the next version of that row and leaves every other row alone.
Single-character restore works for SQLite backups; for PostgreSQL, restore the dump to a test database and
copy the character row from there, or use the database's own tools.

## Passing backups between machines

A `.cbbackup` file is self-contained: copy it anywhere and restore it with the same command. The manifest
records the engine version and database schema it came from, so the restore can verify the archive before
touching a live server. Keep backups on a different disk from the database.
