---
title: "Gameplay"
---

RPG features look different to players but are made of the same few parts. CryBits
builds those parts once.

## Shared vocabulary

```mermaid
flowchart LR
    cond["Conditions<br/>has item, level, variable,<br/>quest state, class"]
    target["Targeting<br/>self, entity, tile, area"]
    eff["Effects<br/>damage, heal, stat change,<br/>give item, warp, teach"]
    cmd["Event commands<br/>say, choice, wait,<br/>branch, set variable"]
    item["Item"] --> cond & target & eff
    spell["Spell"] --> cond & target & eff
    status["Status effect"] --> eff
    quest["Quest"] --> cond & eff
    event["Map event"] --> cond & cmd
    dialogue["Dialogue"] --> cond & cmd
    cmd --> eff
```

| Feature | Recipe |
|---|---|
| Item | conditions to use + targeting + effects |
| Spell | conditions + cost + cast time + cooldown + targeting + effects |
| Status effect | duration + stat changes + effects every N ticks |
| Quest | conditions to start + objectives + reward effects |
| Map event | pages, each with conditions, a trigger and commands |
| Dialogue | event commands that speak and offer choices |

A potion is an effect list. A poison sword is an effect that applies a status. A
trapped chest is a map event. A new effect kind works in all of them at once.

### Extending it

```csharp
[Effect("mygame.knockback")]
public sealed record Knockback(int Tiles) : Effect;

public sealed class KnockbackHandler : IEffectHandler<Knockback> { /* ... */ }
```

In JSON:

```json
{ "type": "mygame.knockback", "tiles": 2 }
```

Effects are an open set because modules add to them. C# 15 `closed` and `union`
types are for results only the engine defines.

## Movement

Characters move freely in any direction ([ADR-078](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0078-characters-move-freely.md)).
The grid is for painting maps and finding paths.

```mermaid
flowchart LR
    keys["Keys or stick"] --> input["Direction for this tick"]
    ai["NPC path"] --> input
    route["Event move route"] --> input
    input --> kernel["Movement kernel<br/>slide along walls"]
    walls["Tile shapes, doors"] --> kernel
    kernel --> pos["New position"] --> area["Entered an area?<br/>warp, event, safe zone"]
```

- Players, NPCs and event move routes use the same kernel.
- A character collides with a small box at its feet, so its head can overlap a wall behind it.
- Characters pass through each other. Doors, chests and other objects can block.
- Arriving on a warp does not trigger it again until the character has left it.

## Combat

A weapon, spell or NPC skill sets its own reach, speed and shape:

| Shape | Example |
|---|---|
| Target | bow shot, heal |
| Arc | sword swing |
| Line | spear, beam |
| Circle | explosion |
| Projectile | fireball that can hit a wall |

An attack has a wind-up, a hit and a recovery, counted in ticks. The server decides who was
hit. Animations follow these times and never change them.

## NPC behaviour

An NPC has a short list of rules. The first rule whose conditions hold decides what it does.

```json
[
  { "when": "health < 30%", "do": "use_skill", "skill": "heal", "every": 300 },
  { "when": "enemy within 2", "do": "attack" },
  { "when": "enemy within 8", "do": "chase", "leash": 15 },
  { "when": "time 20:00-06:00", "do": "go_to", "place": "home" },
  { "do": "patrol", "route": "market" }
]
```

Boss phases are the same rules with a health condition. Conditions are shared with items and
events, and modules can add actions. The example is a sketch; the format is decided in
ticket E23-02.

## Stats are data

Decided in [ADR-070](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0070-stats-equipment-slots-and-item-categories-are-data.md).
A game lists its own stats, vitals, equipment slots and damage types. Derived values
use small integer formulas checked when content is compiled:

```json
{ "id": "attack", "formula": "strength * 2 + weapon.power" }
```

Formulas have no loops, no division by zero and no overflow surprises. Anything more
complex is C#.

## How a spell runs

```mermaid
sequenceDiagram
    participant C as Client
    participant S as SpellCastSystem
    participant E as EffectSystem
    participant V as Vitals and status
    C->>S: cast fireball at target
    S->>S: known? cooldown? mana? range? visible?
    alt not allowed
        S-->>C: rejected, with reason
    else allowed
        S->>S: pay cost, start cast time
        S->>E: apply effects to targets
        E->>V: damage 40, apply burning
        V-->>C: snapshot and events
    end
```

The client may start the animation early. It never decides damage or cooldowns.

## Map events in an online game

The model follows RPG Maker: an event has pages, and the highest page whose
conditions hold is active. Online play changes four things.

| RPG Maker | CryBits |
|---|---|
| Switches are global | Variables have a scope: character, party, map instance or world |
| One player sees the event | Each player can see a different active page |
| Event runs, game waits | It runs per player; others keep playing |
| Autorun freezes everything | Freezes only the player who triggered it |

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Running: talk, touch, enter area or timer
    Running --> Waiting: say, choice or wait
    Waiting --> Running: answer or time passed
    Waiting --> Idle: left, died, timed out or disconnected
    Running --> Idle: finished
```

A running event is a small saved position in a command list, not a thread. Rewards
are applied in one step, so a disconnect cannot grant half of them or grant them
twice. Each run has a command budget per tick, so an endless loop cannot stall a map.

## Built-in features

| Group | Features |
|---|---|
| Core | stats, combat, levels, classes, death and respawn |
| Items | inventory, equipment, hotbar, NPC drops, ground items, shops |
| Magic | spells, status effects, projectiles, areas |
| World | NPC behaviour, spawns, map events, dialogue, quests, warps, day and night, PvP rules |
| Crafting | recipes, professions |
| Social | chat, party, trade; later guilds, friends, bank and auction house |

Every group is optional.

## Feature layers

Code is laid out by feature: `Gameplay.Shared/<Feature>`, `Gameplay.Server/<Feature>` and `Client/<Feature>`
use the same names. A feature folder in `Gameplay.Server` uses its own layer and the layers below, never in a circle. A higher
layer is told by an event, and systems that need an order across features give it by name (`RunsAfter`,
`RunsBefore`). `FolderCircleTests` in the architecture tests
reads the compiled code and fails on any circle between folders.
