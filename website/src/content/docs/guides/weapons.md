---
title: "Weapons that feel different"
---

A weapon can have its own reach, shape, timing and speed. Open the item in the editor, put it in the
**Weapon** slot and turn on **Has its own attack**. Items without it, bare hands and NPCs use
`attackRangeTiles`, `attackShape`, `attackWindUpTicks`, `attackHitTicks` and
`attackRecoveryTicks` from the rules.

| Field | What it does |
|---|---|
| Shape | `Target` hits only the aimed foe, `Arc` hits in front, `Line` thrusts straight ahead, `Circle` hits all around, `Projectile` shoots |
| Reach (tiles) | How far the swing or the shot goes |
| Wind-up (ticks) | Ticks before the blow lands; `0` uses the rule |
| Hit (ticks) | Ticks the hit lasts, with the blow landing on the first; `0` uses the rule |
| Recovery (ticks) | Ticks after the hit before another attack may start; `0` uses the rule |
| Most targets | How many one swing may hit, nearest first; `0` is no limit |
| Damage (percent) | The share of the normal damage each hit deals |
| Shot speed | World units each tick (1024 is one tile), only for `Projectile` |
| Shot picture | Empty draws a plain arrow shaft |
| Attack sound | Empty uses the game's swing sound |

A swing starts on its wind-up, lands on its scheduled tick and cannot start again until wind-up,
hit and recovery have all passed. The hit is checked again when it lands: a target that died, left
the map, moved out of the shape or reach, or stepped behind a wall is not hit. The same shape and
reach test that the server uses picks targets in the game window, so a line thrust only picks what
is straight ahead.

In the sample, the general store sells a dagger (quick, one target) and a hunting bow (reach 7). The
lance thrusts two tiles in a line and the woodsman's axe sweeps around, hitting up to three.

Players hold the attack key to keep attacking. A shot flies to where its target stood, stops at a wall
and hits the first character it may hurt. A character has at most four shots in the air.

## Cost at 200 players

A swing looks at every character in the zone once. A shot does the same once for each quarter tile it
flies, only while it is in the air.

## Current limits

No ammunition, attack series, charged attack, knock back, effects on hit or animation per weapon yet.
The editor draws no preview of the shape.
