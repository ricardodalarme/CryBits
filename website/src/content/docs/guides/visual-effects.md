---
title: "Visual effects"
---

A visual effect is a small show: particles, animated pictures, light, shake, flash and a
sound. Make them under Definitions, then choose them where they belong. Every choice is
optional. An effect is only for show and never changes the game.

| Where you choose it | Field | When it plays |
|---|---|---|
| Spell | Casting | On the caster for as long as the spell is being prepared |
| Spell | Cast | On the caster when the spell goes off |
| Spell | Projectile | Around the shot while it flies |
| Spell | Impact | On whom it hits, where a shot ends, or once in the middle of an area |
| Status | Visual | On the character for as long as the status lasts |
| Weapon (item or monster) | Attack effect | On the attacker at every attack, hit or miss |
| Weapon (item or monster) | Shot | Around the arrow or shot while it flies |
| Weapon (item or monster) | Hit | On whom the attack hits, or where a shot ends |

Items, events, dialogue and quests play an effect with the `play_visual` effect.

## Effects that last

Casting, projectile and status effects repeat for as long as the thing lasts, then their
particles finish and disappear. They do not shake or flash the screen. Someone who arrives in
the middle sees them too.

For a trail behind a shot, leave "follows" off. A shot with an effect and no projectile
picture is drawn as the effect alone.

## Moments

"Also plays on" makes an effect play by itself, for every character, without being chosen
anywhere: level up, death, heal, critical hit, block, miss (or dodge), pick up, and appear
(coming back to life or going through a door). Every effect that names a moment plays.

A step on a kind of ground is not a moment yet.

## Hit feel

An effect that hits someone can carry three things. All are picture only: nobody moves in the
game and nothing is slower.

| Field | What happens |
|---|---|
| Hit stop (ms) | The two characters freeze for an instant |
| Push (pixels) | The one hit is knocked back and comes back |
| Character flashes (ms) | The one it happens to flashes white; off with reduced flashing |

A status with a color tints the character while it lasts.

## Making an effect

Definitions, then Effects. The picture on the right plays what you are editing, with the code
the game uses, and starts over after every change. Nothing you choose above it is saved.

- **New from preset** adds a ready-made effect (fire, ice, heal, slash, level up, dust, rain
  splash, explosion, poison cloud, smoke). They need no picture files. **Duplicate** copies one.
- **Play as** shows it once, held while something lasts, or flying as a shot.
- **Behind** chooses grass, a light or dark floor, night (to see lights) or the starting map.
- Drag the time line to look at one moment; turn the wheel over the picture to zoom.
- **Cost** says how many pieces it has. **Used by** says where it is chosen.

The preview is silent. "Turns with character" expects a picture drawn facing right.
