# Visual effects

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
| Weapon (item or monster) | Shot | Around the arrow or shot while it flies |
| Weapon (item or monster) | Hit | On whom the attack hits, or where a shot ends |

Items, events, dialogue and quests play an effect with the `play_visual` effect.

## Effects that last

Casting, projectile and status effects repeat for as long as the thing lasts, then their
particles finish and disappear. They do not shake or flash the screen. Someone who arrives in
the middle sees them too.

For a trail behind a shot, leave "follows" off. A shot with an effect and no projectile
picture is drawn as the effect alone.
