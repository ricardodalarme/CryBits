---
title: "Banks"
---

A bank keeps a character's items and money somewhere safe. It is a definition of its own, so every
place that opens the same bank shows the same contents, and places that should not share name
different banks.

## Make one

1. In the editor, open **Banks** and add one. Give it a name.
2. Open it from an NPC (the NPC's **Bank** field) or from an event (the **Open bank** command).

| Field | What it does | Start value |
|---|---|---|
| Squares per tab | How many stacks one tab holds, 1 to 40 | 30 |
| Tabs | Tabs every character has for free | 1 |
| Account tabs | Tabs all characters of one account see; 0 means there is no account bank | 0 |
| Tabs for sale | More tabs that can be bought, for each part | 0 |
| Tab price | Price of the first bought tab; the second costs twice that, and so on | 100 |
| Stack size | How many of a stackable item one square holds; 0 uses the item's own | 0 |
| Fee | Money taken for each deposit of an item; 0 is free | 0 |
| Never takes | Items this bank refuses | none |
| Tab names and pictures | A name and picture per tab, in order; other tabs are numbered | none |

Free and bought tabs together are at most 8. Quest items are never taken. An item marked
**Bound to the character** goes into the character's own bank but not the account bank.

## What players do

Click or drag an item between the bag and the bank; Shift-drag splits a stack. The amount button
chooses how much one click moves. A deposit goes to the tab on screen. **Sort** stacks and orders
that tab. The search box looks through every tab and hides what does not match in the bag.
**My bank** and **Account bank** are separate; only one character of an account can use the account
bank at a time.

A bank closes when the player walks away. It cannot be used while trading or in combat.

## Changing a bank that players already use

Making a bank smaller, or removing its account tabs, keeps what is in it: players can still take
it out, and cannot put more there.

## Nothing is lost

The bag and the bank are written in one database transaction, with the history of the move. A
server that stops at any moment comes back with a whole number of moves. A character can have one
move waiting to be written at a time.

## Scripts and modules

`BankSystem.Open` opens a bank for a character, and the `rpg.bank_*` commands are the ones the
built-in window sends. `IBankVaults` is the storage port.

## Agents

`talk` to the banker, then `bank_deposit`, `bank_withdraw` and `bank_do` (mine, account, sort,
buy_tab). `observe` lists what the open part holds.

## Cost

Nothing runs for a player without an open bank. An open bank costs a few distance and state checks
each tick. A move costs one pass over at most 8 tabs of 40 squares, sends the changed part
(at most 16 stacks per message) to that player only, and writes one transaction. With 200 players
at one banker each clicking once a second, that is 200 transactions a second.
