# Item and money history

The server keeps an append-only ledger of every item and money change it simulates: creation (loot, shop
stock, quest reward, admin), movement (trade, drop, pickup) and destruction (shop payment, consumption).
An entry records the time, the character, the item or currency, the amount, the character's balance before
and after, the reason, the other character when there is one, the trade identity and the ground stack key.
The repository never updates or deletes a row except through the explicit retention prune.

## How it is written

- The simulation only enqueues a fact on the authoritative tick through `IItemHistoryJournal`; it never
  touches the database on the tick.
- `ItemHistoryWriter` drains the queue off the tick in batches, links a trace identity across moves so one
  item can be followed from birth to now, joins small identical changes within 30 ticks into one row, and
  retries a failed append instead of dropping it. It flushes what is queued when the server stops.
- A row carries a `TraceId`. Creations start a trace; a move carries the source lot's trace to the other
  side; a destruction keeps the last trace. Trades record the trade reference so a trade can be reversed.

Rows can be kept for a limited time per kind with:

```bash
crybits history prune --before 2026-01-01 --kind moved --database "Data Source=crybits.db"
```

## Finding problems

```bash
crybits history follow <trace-id|entry-id|item-id> --database "Data Source=crybits.db"
crybits history day Aria --date 2026-12-23 --database "Data Source=crybits.db"
crybits history report --date 2026-12-23 --database "Data Source=crybits.db"
```

`follow` matches a trace, a single entry, or an item definition and prints the timeline. `day` shows one
character's entries and totals. `report` shows money made and spent per reason for the day, the richest
characters from their latest money balance, and alerts:

- `money.large_change`: one money change at or above `--large-money`.
- `money.daily_volume`: a day's money volume at or above `--daily-money`.
- `money.one_way_same_account`: money moving one way between characters of the same account at or above
  `--one-way-min`.
- `item.duplicate_trace`: the same unique trace was created more than once.

The report prints alerts for a person to read; sending them to a web address belongs to E31-08.

## Repairing

Repair commands write the character row change, the new ledger entry or entries, and an administrative
audit row in one transaction. Run them while the server is stopped (or with the character offline); a
running session keeps its own copy and would overwrite a row changed behind it.

```bash
crybits history undo-trade 42 --database "Data Source=crybits.db"            # preview, exit code 2
crybits history undo-trade 42 --database "Data Source=crybits.db" --force     # apply
crybits history take Aria 88888888-8888-8888-8888-888888888888 2 --database "Data Source=crybits.db"
crybits history give Aria 88888888-8888-8888-8888-888888888888 100 --money --database "Data Source=crybits.db"
```

`undo-trade` shows the reverse moves and changes nothing until `--force`. `give` and `take` require the
item definition identity; `--money` marks the row as currency. Every repair records the requester in the
administrative audit trail as well as the ledger.

## A copied sword in five minutes

1. Follow the sword's item definition to find where the copies came from:
   `crybits history follow <item-id> --database ...`. The shop entry and its trace show the purchase.
2. Remove the copies: `crybits history take Aria <item-id> 2 --database ... --requester admin`.
3. Give the paid money back: `crybits history give Aria <currency-id> <price> --money --database ...
   --requester admin`.
4. The ledger shows both admin rows and the audit trail shows who did it.
