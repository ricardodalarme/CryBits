# Map events: chests, gates, traps and signs

An event is a thing on a map that does something: a chest, a lever, a gate, a trap, a sign. You make
it from data, with no code. The sample village has one of each.

## The two parts

1. The **event** (`definitions/events.json`) says what it does. It has a name and one or more pages.
2. A **placement** (in the map file) says where it is. The same event can be placed many times.

## Pages

A page has the conditions under which it shows, what sets it off, a picture, and the commands it runs.
The last page whose conditions hold is the one a player sees. If none holds, the player sees nothing.

| Field | Meaning |
|---|---|
| `conditions` | The same conditions as dialogue: variables, items, level, quests, chance. |
| `trigger` | `talk` (the talk key, E), `enter` (walking on) or `leave` (walking off). |
| `picture` | A texture asset, drawn on each tile the placement covers. |
| `blocks` | Whether players can walk through it. |
| `layer` | `below`, `same` or `above` the characters. |
| `commands` | What happens, in order. |

## Commands

| `do` | Fields | What it does |
|---|---|---|
| `effects` | `effects` | Gives, takes, heals, hurts, sets switches. All of them happen or none does. |
| `say` | `text` | Shows a line and waits for the player. |
| `choices` | `text`, `choices` | Asks a question. Each choice has `text`, optional `conditions` and `commands`. |
| `if` | `conditions`, `then`, `else` | Branches. |
| `wait` | `ticks` | Waits (30 ticks are a second). |
| `repeat` | `commands` | Runs them again and again until `break`. |
| `break` | | Leaves the repeat. |
| `notice` | `text` | Writes a line in the player's log without stopping. |
| `sound` | `sound` | Plays a sound asset for the player. |
| `call` | `event` | Runs the commands of another event's first page, so shared commands are written once. The called event's conditions and later pages are ignored: guard a shared reward on the calling event. |
| `end` | | Stops. |

## Once per player, or shared

A switch or variable whose key starts with `self.` belongs to one player and one placement. A chest
that sets `self.opened` and has a second page requiring it pays each player once, however they log
out, lose the connection or restart the server.

A variable with `world` scope is shared. A lever that sets `village_gate`, and a gate whose second
page requires it, opens the gate for everyone.

Put a shared reward in the page's **first** `effects` command, together with the switch that marks it taken. A page's conditions
are checked again when its first effects are applied, so a second player, or one who comes back to a
line they left open, gets nothing once the switch is set. Only that first command is checked. A reward in
a later command, or a switch set apart from its reward, can be taken twice, and a `say` or `wait` between
them keeps that open for as long as the player likes. Checking the game warns about both.

If a later effect is refused (a full bag), the player keeps what was given and can use the same copy
again to finish.

While an event waits, its player cannot start another one.

An event with `oneAtATime` refuses a second player while the first one is using it.

## Ready objects in the editor

Choose the **Object** tool on a map, open the **Inspector** tab and pick a chest, sign, spikes, locked
door, lever or gate. Fill in what it asks for (a chest's item, a door's key, the switch name a lever and
its gate share) and click a tile. Each is an ordinary event underneath. To take one away, select its tile
and press **Remove object**. A game that names its pictures `event-<kind>.png` (and `-open`, `-on`, `-off`)
gets them chosen for you.

## The event editor

Open **Definitions**, choose the **Events** tab and pick an event, or press **New**. Each page has its own
trigger, picture and conditions. The commands read as sentences: select one to edit it below, **Add** puts
a new one after it (or inside a selected `Then`, `Else` or answer), and **Up**, **Down** and **Remove** work
on the selected one. Every change can be undone.

## A welcome gift

A page with the trigger `arrive` runs when a player arrives at the map, joining the game included. Put an
unseen event with that trigger on the map where players start, give the gift and set a `self.` switch in one
command, and add a second page that requires the switch. The **Welcome gift** ready object does this.

## Ready examples

Look at `samples/StarterGame/definitions/events.json`: a chest, a garden gate, a lever, spikes, a
sign and a fence.

## Place one

With the content tools, `place_event` puts a copy on a map (`width` and `height` for an area) and
`remove_event` takes it away. In a map file:

```json
"events": [
  { "key": "e7e71000-0000-4000-8000-000000000001", "event": "e7e70000-0000-4000-8000-000000000001",
    "position": { "x": 16, "y": 13 } }
]
```

Each placement needs its own `key`. Keep it: what a player has done with a copy is stored under it.

## Not yet

Monsters and projectiles are not stopped by blocking events, events do not move, and there is no
editor screen for them yet.
