# Ground Areas, Traps and Summons

A ground area is a persistent shape left behind by a spell, effect, script or module. It warns
before it acts, pulses its effects, and can grow, move or follow its caster. A trap is an area
variant: it stays hidden from enemies until they detect it, is visible to the owner and party, and
is set off once when an enemy enters. Areas and traps are content: make them in the editor's
**Areas** tab or in a `definitions/areas.json` file with an `areas` array.

## What an area has

| Field | Meaning |
|---|---|
| `shape` | `circle`, `line` (starts at the anchor and runs forward), `cone` (60° half-angle, capped by its length) or `rectangle` (axis-aligned, centred on the anchor) |
| `radiusTiles`, `lengthTiles`, `widthTiles`, `heightTiles` | The shape's sizes in tiles (1 to 32) |
| `warningTicks` | Ticks before the first pulse; the ground shows a warning meanwhile (30 ticks = 1 second) |
| `pulses`, `pulseIntervalTicks` | How many times it pulses and the pause between pulses; `pulses: 0` lasts until its source dies or leaves the map |
| `growPerPulseTiles`, `movePerPulseTiles` | Growth or movement after each pulse; a moving area stops at walls and the map edge |
| `followCaster` | Whether it stays on its caster like an aura (cannot be combined with moving) |
| `targets` | `enemies`, `allies` or `everyone` |
| `enterEffects`, `stayEffects`, `leaveEffects` | Effects on entering, on every pulse, and on leaving or ending; their target must stay `target` because the area chooses the targets |
| `isTrap` | Turns the area into a trap; defaults false |
| `maxPerOwner` | Most live traps of this definition one owner may have (1 to 32, default 3) |
| `detectionStatusKey` | Optional active status key that reveals a trap, such as `detect_traps` |
| `perceptionStatKey` | Stat key an enemy checks to notice a trap (built-in or content stat, default `will`) |
| `perceptionDifficulty` | Perception value needed to notice a trap; 0 disables the perception check |
| `detectionRadiusTiles` | How near an enemy must stand to notice a trap (1 to 32 tiles) |

A spell leaves an area through its `area` field instead of instant `effects`, `radiusTiles` or a
projectile. The area's `target` and `source` still feed the normal combat, safe-area, party and
kill-credit rules through the shared effect path. Areas are transient and are not saved.

## Traps

Set `isTrap` on an area to make a trap. It keeps the same shapes and edge geometry, but has trap
semantics:

- **Hidden from enemies, visible to the owner and party.** An enemy can notice a trap only within
  `detectionRadiusTiles` when it has the `detectionStatusKey` active or its `perceptionStatKey` is
  at least `perceptionDifficulty`. A trap whose owner becomes invisible is hidden from everyone but
  the owner, and the owner's party loses the friendly key on the next tick.
- **Set off by an enemy entering.** The trap triggers when an enemy enters its shape after it is
  armed. `warningTicks` is the arming delay, `enterEffects` is what triggers, `pulses` is the number
  of triggers (0 re-arms forever) and `pulseIntervalTicks` is the cooldown before it re-arms. A trap
  must target enemies and must not use `stayEffects`, `leaveEffects`, growth, movement or following;
  validation explains each of those rules.
- **Limit per player.** The limit is per owner and per trap definition: one owner may have at most
  `maxPerOwner` live traps of the same definition. A cast at the limit is refused with a message
  naming the limit before mana, items or cooldown are spent; a direct `AreaSpawnRequest` past the
  limit is ignored at the area system. Only a live owner may place one; a trap is removed when its
  owner dies, changes map or connects away, and no trap survives a restart because traps are not
  saved.
- **Re-arming needs a new entry.** A trap reads its trigger from entering contacts: a character who
  stays inside a reusable trap that already triggered on them keeps the contact, so it triggers on
  them again only after they leave and enter again. Multiple enemies entering in one tick still
  produce one trigger.
- **Rules and credit.** Trigger effects use the owner as their source, so safe-area, PvP, party and
  kill-credit rules match a blow from the owner. A hostile trap does not fire against a protected
  enemy in a safe place. On a leave effect without a live source, hostile effects are refused;
  `removeStatusEffect` and `warpEffect` are treated conservatively as hostile even when a removal
  would cleanse a debuff.
- **Detection is server-side.** The server filters the trap entity out of an enemy's interest set
  until detection succeeds, so an unseen trap is sent neither in a snapshot nor in a public event.
  The client draws visible traps with the same shape overlay; the owner and party see friendly `+`
  markers and detected enemies see hostile `!` markers.
- **Sample.** The starter game has a **Hunter's snare** trap (`hunters_snare` area and spell), a
  **Detect traps** spell and a `detect_traps` status. The trap damages the first enemy that steps
  on it; `detect_traps` reveals it for a while. The area, spell and status names are localized in
  English and Portuguese (`area.hunters_snare.*`, `spell.hunters_snare.*`,
  `spell.detect_traps.*`, `status.detect_traps.*`). The existing play tools cast
  `Hunter's snare` or `Detect traps` and `change_definition` tunes the trap or detection fields.

## Summons

A summon is a temporary creature, turret or totem called by a `summon` effect. It appears as a normal
NPC for rendering, collision, movement and replication, with a server-only owner binding. Make a
summon in the editor's **Summons** tab or in `definitions/summons.json` with a `summons` array:

| Field | Meaning |
|---|---|
| `npc` | The NPC template whose picture, movement speed and attack shape the summon uses |
| `durationTicks` | How long the summon stays before it disappears (1 to 18000; 600 is 20 seconds) |
| `maxPerOwner` | Most live summons of this definition one owner may have at once (1 to 32) |
| `order` | `follow` keeps it near its owner; `stay` keeps it where it appeared, like a turret or totem |
| `attacksOwnerTarget` | Whether it attacks whoever its owner last attacked |

- **Stats come from the owner.** A summon resolves its combat attributes through the same single
  derivation as its owner (class, allocated points, equipment and active statuses), not from the
  template's `stats`. The template still supplies its sprite, tint, movement speed, vitals, faction,
  enemies and weapon shape; its own behaviour rules and spells are not used for the summon.
- **Orders and targeting.** A following summon walks toward its owner when it falls more than two
  tiles behind. When `attacksOwnerTarget` is on it chooses the owner's last attacked target first,
  then the foe that hurt it, then the nearest hostile NPC of its template's faction. Ties break by
  ascending handle index. A staying summon never chases, so a turret only hits its target in reach.
- **Limit per owner.** The limit is per owner and per summon definition. A cast at the limit is
  refused with `SummonLimit` before mana, items or cooldown are spent; a direct `SummonRequest` past
  the limit is ignored by the summon system. Several requests in one tick are serialized, so two
  owners may each call their own summon while one owner's second cast is refused.
- **Lifetime and cleanup.** A summon is active while the tick is before `createdTick + durationTicks`.
  It is removed when that tick arrives, when it is defeated, or when its owner dies, changes map,
  starts a zone transfer or disconnects. Summons are transient and are not saved, so a restart leaves
  none behind and old saves are unaffected. Summon entities are never left stranded: the summon
  system removes them in post-simulation after death and threat processing.
- **Credit and rules.** The summon's damage is credited to its owner: `DamageDealtEvent.Credit` and
  `DeathSystem`'s killer name the owner, so experience, drops, quest kills, boss helpers and guilt
  (aggression and PvP protection loss) follow the owner, not the creature. The actual `Attacker` stays
  the summon so clients animate the creature that swung. Safe-area, party, level and PvP rules use
  `FightRules.MayHurt` with the owner as the effective actor, so a summon cannot hurt a player in a
  safe place or bypass protection; a hostile faction NPC may still attack a summon. A killing blow
  landed on the tick an owner dies or leaves the map still credits the owner's live character handle.
- **Client view.** Clients see a summon through the existing NPC replication: its `NpcState` sends
  the template definition and the client draws its sprite, name and animations like any NPC. The
  owner binding (`SummonState`) is server-only and never travels, so owner identity does not leak.
  The template name and picture carry the meaning without relying on colour.
- **Sample.** The starter game has **Spirit wolf** (`summon_wolf`, follows and attacks the owner's
  target) and **Stone turret** (`summon_turret`, stays and shoots up to four tiles), with
  `spirit_wolf` and `stone_turret` summon definitions and templates. Their names and descriptions are
  localized in English and Portuguese (`spell.summon_*`, `summon.*`, `npc.*`). Use `cast`,
  `observe` and `attack` in the play tools to call one, see it nearby and watch its owner receive the
  kill.
- **Modules and scripts.** `SummonRequest` is public: append one to the tick's command buffer with a
  definition, owner, map, point, facing and floor and the summon system creates it in the same tick.
  `SummonSpawnedEvent` and `SummonEndedEvent` are public facts (the ended event says whether the
  duration ran out, the owner left, or the summon was defeated). The built-in `SummonEffect` handler
  uses the same request path, so a module gets identical limits, ownership, stats, AI and cleanup.

## What players see

The area entity replicates with a public `AreaView` containing the shape, current sizes and timing,
plus the target side, but never the owner's durable identity. The player entity also carries an
owner-only `AreaFriends` list with the durable keys of its own and party areas; it travels with the
player's spawn, updates and keyframes (a pristine empty list is omitted), so reconnect, late join,
lost snapshots and non-snapshot ticks all restore the same friendly styling. The client draws every
visible area on the ground:

- **Shape:** a filled circle, line, cone or rectangle with a contrasting outline. A cone uses the
  same circle-capped 60° geometry as the server, so the warning matches the hit.
- **Friends and enemies differ without colour:** friendly areas (the local player's own, or a party
  member's) use plus (`+`) markers; every other area, including environment areas and other
  players' or NPCs' areas, uses exclamation (`!`) markers with a visible gap. The colours also differ
  (cool blue for friendly, warm red for hostile), but the symbols carry the meaning on their own.
- **Warning time is visible:** a runway bar above the area shows the remaining warning before the
  first pulse, then the time to the next pulse. Quarter ticks keep the bar readable in grayscale.
- **Floors:** a ground-floor warning draws above tiles; a raised-floor (bridge/stairs) warning draws
  above the fringe and below the characters on that floor, so a warning on a bridge is not hidden
  by bridge art.
- **Raised floors and layout:** the overlay is world-space and has no Gum window to restyle; it
  shares the same draw-list primitives as the map and editor renderers.

Area names and descriptions are ordinary localization keys in English and Portuguese. The sample
area uses `area.cyclops_slam.name` and `area.cyclops_slam.description`.

## Modules and scripts

`AreaSpawnRequest` is public. Append one to the tick's command buffer to leave an area at a map
position, facing and floor; the area system creates it later in the same tick. It is the same path
the built-in spell system uses, so a module or script gets identical warning, targeting, growth and
cleanup rules.

Areas emit public facts:

- `AreaSpawnedEvent` when an area is created.
- `AreaEffectEvent` when an area triggers its enter, stay or leave effects for a target.

Both are delivered only to observers whose alias table holds the area entity. The source is
cleared per viewer when that viewer cannot see the owner. Friendly styling comes from the
owner-only `AreaFriends` list on the player entity, not from either event. A trap hidden from an
enemy has no alias in that enemy's observer table, so it is sent neither in the enemy's snapshot
nor as an event; nothing in `AreaView` names the owner. When an owner turns invisible, the trap is
hidden from non-owners and the owner's party loses its friendly key on the next tick. `AreaFriends`
is an opaque list of area keys: it never names an owner, but off-screen own or party areas on the
same map still occupy its slots. It holds at most 32 keys; if a player has more than 32 friendly
areas, extra areas fall back to hostile styling until a slot frees.

## Cost with 200 players in one place

The server uses the zone spatial index for contacts and pulses. Each tick it does O(N) work over
characters with positions and health, plus a spatial AABB query per active area for the characters
inside that area's bounds. With 200 players in one place and 10 overlapping areas covering all of
them, that is about 2,200 integer shape/floor checks per tick (about 66,000 per second at 30 Hz),
with reusable lists and a reusable contact map and no per-tick collection allocations. On top of
that, `UpdateFriends` scans every player against every active area on their map each tick: 200
players × 10 areas is about 2,000 source/definition reads, and each player's 520-byte `AreaFriends`
value (32 keys of 16 bytes plus count and change marker; about 104 KB alongside the 200 520-byte
`AreaFriends` copies built while scanning) is copied when the friendly list is rebuilt; unchanged
lists are not sent. A character inside areas carries an `AreaContact` list of up to 64 handles (512
bytes; about 100 KB for 200 such characters). Areas are not saved, so there is no save or load cost.
Traps reuse the same contact query and only trigger on a new contact, with no pulse scan while
armed. Trap visibility adds a `TrapSight` check per visible candidate per observer in the interest
query (200 players × 10 traps = 2,000 checks), reading the owner, detection status and, only for a
non-owner in range, the perception stat; that check computes built-in and flat custom perception
without allocating a change list per viewer, falling back to the derived-stat pipeline only for a
derived custom perception stat.

Summons add one entity and a small `SummonState` record per live summon, capped by each definition's
`maxPerOwner` (1 to 32 per owner; a typical game has one or two). Creation and cleanup are O(S) over
live summons per tick (200 players with one summon each is 200 checks), and each summon's follow and
target selection is a query over nearby NPCs only when it has no owner target; movement uses the same
path planner budget (`MaxSearchesPerTick`) as NPCs. Summon damage adds no new allocations on the hot
path: it reuses the single stat derivation and the shared combat pipeline. The wire adds the normal
NPC spawn/update for each visible summon and no owner identity; a 200-player crowd with one summon
each has about 200 extra NPC entities, comparable to an authored NPC crowd, and no summons are saved.

On the client, drawing one visible area is at most about 197 batched rectangle commands (a cone is
32 strips for the outline and 32 for the fill, up to 64 markers at two rectangles each, and the
runway bar with its ticks); 10 visible areas are about 2,000 commands in the existing world batch.
There are no new textures and no per-area client state; areas disappear with their replicated
despawn. Shapes and timings are sent once in `AreaView` and updated only when the area changes.
`AreaFriends` holds at most 32 keys and writes only the used keys (one count byte plus 16 bytes per
key): a changed empty list costs one body byte to clear the client, a pristine list is omitted, and
updates travel only when the list changes. If more than 32 own or party areas exist on the map,
the remaining areas draw with the hostile `!` style rather than failing to draw.

## Example

`samples/StarterGame/definitions/areas.json` defines **Ground slam**, a two-tile warning circle used
by the cyclops boss through the `cyclops_slam` spell. The boss casts it in its second phase; the
radius, warning and damage are all content fields.
