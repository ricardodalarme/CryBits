---
title: "Quest goals"
---

A quest with `repeat` set to `always` is offered again once handed in; with `daily`, the next day, which
turns at midnight UTC. Quests that require it stay unlocked.

A quest holds up to four goals, and all of them must be met before it can be handed in.
Each goal is exactly one of these.

| Goal | In the file | Counts when |
|---|---|---|
| Defeat | `kill` | The player, or a party member on the same map, defeats that kind of NPC. |
| Bring | `item` | The item is carried. It is taken at hand-in. |
| Talk | `talk` | The player talks to that NPC, which needs a dialogue, a line or a shop. |
| Go to | `reach` | The player is on that map. Once reached it stays reached. |
| Variable | `variable` | A variable of the player reaches `count`. It follows the variable both ways. |

`label` replaces the generated words of a goal and is required for a variable goal. An event can set a
variable, so a variable goal also covers "open the chest" or "pull the lever":

```json
{ "variable": "bridge.planks", "count": 3, "label": "quest.bridge.planks" }
```
