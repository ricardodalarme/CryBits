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
| `shop` | `shop` | Opens a shop. No shopkeeper is needed. The event goes on without waiting for the window to close. |
| `walk` | `direction`, `tiles`, `npc` | Walks the player, or the nearest NPC of that kind, and waits until it arrives or is blocked. |
| `face` | `direction`, `npc` | Turns them. Without a direction, the NPC turns to the player and the player to the event. |
| `visual` | `visual`, `atEvent`, `npc` | Shows a visual effect on the event, an NPC or the player. Everyone nearby sees it. |
| `spawn` | `npc`, `count` | Brings NPCs next to the event until this copy of it has that many of the kind alive (1 to 8). |
| `despawn` | `npc` | Takes away the NPCs of a kind that events brought to the map. |
| `hide`, `show` | `npc` | Hides every NPC of a kind from this player, or shows it again. |
| `music` | `sound` | Changes this player's music until they leave the map. Without `sound`, the map's music returns. |
| `look` | `look` | Gives the character another look of their class. A look of another class changes nothing, so give one `look` for each class that should change. |
| `title` | `text` | Writes words under the character's name for everyone, up to 32 characters. Without `text`, takes them away. |
| `nameColor` | `color` | Colours the name, as `#RRGGBB`. Without `color`, the usual one. |
| `giveQuest`, `finishQuest` | `quest` | Gives a quest the player may take, or hands in one whose goals are met and pays its reward. Otherwise nothing happens and the event goes on. |
| `end` | | Stops. |

## Scenes

Tick **The player stands still while it runs** on a page (`holdsPlayer`) to make a short scene. In the
village, the guide post is one: a sparkle, a few lines, and Lia walking to show the road.

- The player cannot walk, but can still be hurt and can still attack.
- A walked NPC is the real one, so everyone sees it move. It stays where it was sent until the scene ends,
  then walks back the way it came. If it is in a fight, the fight wins.
- Only one player's scene moves an NPC at a time. Another waits up to 20 seconds, then goes on without it.
- A player being walked is always held, even without the tick.
- After two minutes with nothing asked, the server ends the scene, so a mistake cannot lock a character up.
  Checking the game warns about a repeat with no `break` or `end` that keeps the player still.

## Bringing and hiding NPCs

`spawn`, `despawn`, `hide` and `show` differ in who they change.

- A spawned NPC is real: **everyone** sees it, fights it and gets its loot. It does not come back when killed,
  and is gone after a server restart. One zone holds at most 64 of them.
- Running `spawn` again only tops the number up, so a player cannot flood a map by using an event over and over.
  Killing them and ringing again brings more: guard it with a variable if the reward should not be repeated.
- `despawn` leaves alone the NPCs placed on the map in the editor.
- `hide` changes only **this player**, and is remembered with the character. A hidden NPC cannot be seen,
  talked to, traded with or harmed by them, and does not attack them. Others are not affected. Up to 32 kinds.

In the village, the old bell calls slimes and sends Tomas indoors.

## Text codes and the character

The words of `say`, `choices`, `notice` and of conversations may hold `{name}` (the player), `{time}` (the
game clock, as `18:05`), `{var.key}` (a variable of the player) and `{world.key}` (a world variable). One
question and its answers can use 8 different codes besides `{name}`.

To change a character's class, use the change class effect in `effects`. To count a quest goal from an event,
make the goal a variable and set it with `effects`. Title, name colour, look and class are kept with the
character.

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

Choose the **Object** tool on a map, open the **Inspector** tab, pick a kind, fill in what it asks for
and click a tile.

| Kind | What it does |
|---|---|
| Chest, Daily chest, Shared chest | Gives an item once per player, once per game day, or to the first player only. A key item is optional |
| Pickup | An item on the ground that comes back after a delay, for everyone |
| Gathering spot | Gives an item, then makes that player wait before gathering again |
| Sign | Says a line |
| Quest board | Offers up to three quests to choose from |
| Locked door | Opens for a player who brings the key item |
| Lever, Gate | The lever turns a switch on; the gate with the same switch name opens |
| Pressure plate | Keeps its switch on while someone stands on it; with a gate, the gate is open meanwhile |
| Spikes | Hurt whoever steps on them |
| Teleporter | Moves whoever steps on it. Without a picture it is a hidden passage |
| Bed or fire, Respawn shrine | Restores health and mana; sets where the player returns after dying |
| Welcome gift | Gives an item to each player the first time they arrive |
| My object | Another copy of an event you already have |

Each is an ordinary event underneath. Select its tile and press **Edit object's commands** to see and
change them, or **Remove object** to take it away. A game that names its pictures `event-<kind>.png` (and
`-open`, `-on`, `-off`) gets them chosen for you; without a picture the object is unseen.

**Your own objects:** give an object's event a name of your own in the event editor. It then stays in the
list when you remove it from a map, and **My object** places more copies. A change to the event changes
every copy.

A pressure plate turns its switch off when nobody is left on it, however the last one left. The same
goes for any event whose **Leave** page does nothing but set world switches.

## The event editor

Open **Definitions**, choose the **Events** tab and pick an event, or press **New**. Each page has its own
trigger, picture and conditions. The commands read as sentences: select one to edit it below, **Add** puts
a new one after it (or inside a selected `Then`, `Else` or answer), and **Up**, **Down** and **Remove** work
on the selected one. Every change can be undone.

## A welcome gift

A page with the trigger `arrive` runs when a player arrives at the map, joining the game included. Put an
unseen event with that trigger on the map where players start, give the gift and set a `self.` switch in one
command, and add a second page that requires the switch. The **Welcome gift** ready object does this.

## Events without a place

These triggers need no place on a map. Make the event and leave it unplaced: it happens to each player
wherever they are.

| `trigger` | When | `about` names |
|---|---|---|
| `firstLogin` | A new character plays for the first time. | |
| `login` | A player joins the game. | |
| `levelUp` | Once for each level gained. | |
| `death` | A player dies. Words show at once; what it gives or changes waits until they are up. | |
| `respawn` | A dead player is up again. | |
| `kill` | A player defeats a character. | a character |
| `equipment` | What a player wears changes. | an item put on |
| `itemGained` | A player has more of an item than before. Taking something off does not count. | an item |
| `questFinished` | A player hands in a quest. | a quest |
| `variableChanged` | A variable changes. A world variable tells every player. | the variable (required) |

Leave `about` out to mean any. Each occurrence counts once, also when the player leaves or the server
restarts before the event has run. Events wait their turn behind the one a player is already in; up to 32
wait. The page is
chosen when the event starts: the last one for that trigger whose conditions hold.

Events of this kind that are due when a player joins or changes zone start a second later, so that the
player sees them. A page with no commands that holds means "nothing this time", as on a map: use it to say
"already done". What could not be given is tried again when the bag changes, but only if the command takes
nothing. Taking off and putting on again counts as a change of equipment each time, and dropping and picking
up, or trading back and forth, counts as gaining an item each time: guard rewards with a variable.

What a character already is when you add such an event counts as no change. An event that gives the very
thing it waits for can go round for ever: guard it with a condition.

## Chat commands

A page with the trigger `chatCommand` runs when a player types its command, such as `/home`. Make the
event, leave it unplaced, and set:

| Field | What it does |
|---|---|
| `about` | The command without `/`: small letters, digits and `_`. |
| `help` | What `/help` says about it. Without it the command is not listed. |
| `values` | Names of up to four things typed after it. `/pay 5 Bruna` with `amount` and `who` sets the variables `arg.amount` and `arg.who`, which conditions and `{var.arg.amount}` can read. The last takes the rest of the line. |
| `cooldownSeconds` | How long before the same player can use it again. A server restart ends the wait. |

The page conditions say who may use it; anyone else is told they cannot. The last page whose values and
conditions hold is the one that runs. A page without commands there means "already done": nothing happens and
no wait starts. Give it the same values as the page before it. `/help` lists the commands that would do
something for the player now; a page whose conditions are about `arg.` values is always listed. A number
typed as a value may be negative, and a word where you expect a number compares as 0, so check the range
(for example `arg.amount` above 0) before using it.

A command wins over an animation of the same name, and a line that names neither is ordinary chat. A player
in the middle of an event cannot start a command. A command refused after the player has already seen
something of it keeps its wait.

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

Monsters and projectiles are not stopped by blocking events, and events themselves do not move. Music chosen by an event is forgotten if the player logs out.
