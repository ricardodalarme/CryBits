# ADR-072: Modules own their save data

**Status:** proposed · 2026-12-22

A character row keeps account, name, map, version and timestamps as columns. All
gameplay state lives in one JSON document with a named, versioned section per
module.

**Why.** `CharacterState` is a fixed 19-field record. A module could not save
anything without changing the persistence project.

**Consequences.** One row write still saves a character atomically. Unknown
sections are preserved, so removing a module does not destroy data. Each module
migrates its own section. Trades write both characters in one transaction.
