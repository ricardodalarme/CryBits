# Equipment slots, item categories and damage types

A game can have two ring slots, a cape, a tree of item categories, fire damage and its own rarities. All
of them are content, made in the editor or with the content tools.

## Equipment slots

**Definitions > Slots** defines a slot by key, name, short name, icon, position in the equipment window,
the item categories that fit, how many copies exist (two rings), the look layer it draws and the level it
opens at.

- The six built-in slots (`weapon`, `armor`, `helmet`, `shield`, `boots`, `accessory`) stay available and
  keep their enum values. Content slots follow them in catalog order, each expanded by its copies.
- An item names a content slot with `equipSlotId` and a category with `category`.
- A slot whose category list is empty accepts any equipment item. Otherwise the item's category must be
  the named category or one of its descendants, so a rule for `weapon` covers `sword`.
- A slot with a required level rejects a character below it; the item stays in the bag.
- An item whose `Extra` look layer has no authored role takes the slot's `lookRole`, so a ring can draw on
  the accessory layer.

## Item categories

**Definitions > Categories** forms a tree: `weapon > sword`, for example. Each category has a key, icon,
sort order, an optional parent and whether it appears as a filter. A rule for a parent covers every
descendant. Validation rejects a missing parent, a category that is its own parent and any parent loop.

## Damage types and resistance

**Definitions > Damage** defines a type by key, name, icon, colour, hit sound and hit effect. Classes,
NPCs, items and (later) status effects carry a resistance list measured in parts per thousand:

- `0` is neutral, `500` halves damage, `1000` is immune.
- `-500` adds half again, `-1000` doubles damage, below `-1000` heals instead.

The sample game defines fire damage, gives the staff fire damage and makes the slime weak to fire
(`perMille: -1000`). A hit with a typed weapon applies the target's resistance and the result is shown in
the damage number.

## Rarities

**Definitions > Rarities** defines a key, name, colour, sort order, optional drop sound and ground light.
The client colours an item's slot accent and tooltip title from the content rarity colour, falling back to
the built-in colour when an item names none.

## Tools

The MCP content tools list, add, read, change and delete each kind (`stat`, `vital`, `slot`, `category`,
`damageType`, `rarity`), and `find_uses` finds items and slots that reference a category, slot, damage type
or rarity.

## Current limits

Category filter buttons in the inventory, shop and auction house, rarity drop sounds and ground light are
still open work.
