# The minimap and the map

Every map has a minimap in the top right corner, drawn from its own tiles. A game needs no setup.

## What it shows

| Mark | Meaning |
|---|---|
| Small arrow in the middle | You, facing the way you look |
| Doorway | An exit to another map |
| Money bag | A shopkeeper |
| `!` | Someone with a quest for you |
| `?` | Someone you can hand a quest in to |
| Round dot | Another friendly character |
| Diamond | A member of your party |
| Cross | Where you died, until you walk back there |
| Flag | A note you wrote |
| `x` and skull | A monster and a boss, only if the game allows it |

Shapes differ, so colour is never the only clue. Party members, your mark, the place you died and a
finished quest stay on the edge when they are out of view and point the way.

Right click the minimap to put a mark down, and again on it to take it away. `+`, `-` and the
mouse wheel zoom.

Zoom and round or square are also in the Options window (`O`), and are saved with your other options.
The minimap itself has no buttons.

## The map window

`N` (rebindable) opens the whole map you stand on, with the names of its places and your coordinates.

- The list beside it names shops, quests, your party, your notes and the exits. Type to search it, and
  choose a row to put a frame around the place.
- Click the map to choose a spot. Right click to write a note there, or to take the note there away.
  **Add note** and **Remove** do the same for the chosen spot, or for where you stand.
- Notes go on the map you stand on. A map holds 16 notes, of 40 characters each. They are saved with your character; no one else sees them.

## Fog

The parts of a map a character has not been to are covered, on the minimap and on the map. Walking
uncovers the ground around you, and it stays uncovered: it is saved with the character. Shops, quests,
friendly characters and exits show once their place is uncovered. Your party, your notes and the place
you died show through the fog.

## What a player is told

The server lists, twice a second and only when something changed, the party members on your map,
the friendly characters who cannot be attacked, trade or talk, your notes and the place you died. A character
an event hid from you, or still under your fog, is left out. Monsters are never listed; with the rule on, the game marks only
the ones already near enough to be seen.

## For makers

- Map properties, **Minimap**: turn it off for a map, draw a picture instead of the tiles, or uncheck
  **Fog on unvisited places** to show the whole map from the start. In a map file this is
  `"minimap": { "fog": false }`.
- Rules, **Minimap and map**: mark nearby monsters. In `rules.json` this is
  `"map": { "showEnemies": true }`. It is off unless set.
