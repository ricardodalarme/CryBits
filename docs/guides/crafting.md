# Crafting

Players turn materials into items at a crafting place, such as an anvil or an alchemy table.

## Make one

1. In the editor, open **Crafting places** and add one.
2. Give an NPC that place in its **Crafting place** field. It can be an object, such as an anvil, or a
   person, such as a smith.
3. Open **Recipes** and add one: where it is made, its materials and its results.

| Field | What it does |
|---|---|
| Made at | The crafting place the recipe needs; empty means it is made anywhere |
| Must be learned | Players see and make it only after they learned it |
| Materials | 1 to 8, each an item or a category, used up. Add the currency item to make it cost money |
| Tools | Up to 8 items the player must carry, or wear one of; they stay |
| Results | 1 to 8 items the player receives |
| Time (ticks) | How long one takes (30 ticks = 1 second); zero makes it at once |
| Chance to succeed (%) | How often it works |
| Failure keeps materials | When off, a failed attempt uses the materials up |
| Making requires | Conditions, such as a level or a quest |

A material that names a category, such as wood, takes anything in it or in a category inside it. Named
items are used first, then the narrowest categories, and a slot offered in a trade is left alone.

The content check warns about a recipe that gives back more of a material than it uses.

A game without recipes and crafting places shows nothing of this.

## Teaching recipes

Switch **Must be learned** on, then give the effect **Learn recipe** (`learn_recipe`) to whatever
teaches it: a dialogue choice of a teacher, a map event, or an item such as a scroll. A lesson in a
recipe already known is refused, so it is not paid for and the scroll stays in the bag. What a
character learned is saved. A game has at most 128 recipes that must be learned. In the sample, the
elder teaches the Monster Tonic and the general shop sells it as a written recipe; it takes any four
reagents.

## What players do

Talk to the crafting place, or press **H** anywhere for the recipes that need no place. Click a
recipe to choose it, then click it again or press **Make**. **-** and **+** set how many to make; they
are made one after another, with a progress bar, and **Stop** ends the run. Moving, being hit,
closing the window or losing the connection ends it too, and the game says why when you moved or were
hit. The box above the list searches by the name of the recipe or of what it gives; **All recipes** switches
to **Can make now**. A recipe not yet learned is not listed. A recipe whose requirement you do not meet is marked and cannot be made. The window lists each material and tool with
what the player has, and says which are missing. It closes when the player walks away from the place.

## Nothing is lost

Each item made takes its materials and gives its results in one step, when its time is up. If the
materials are not all there, or the results do not fit in the bag, nothing is taken. An interrupted run
keeps what is already made and every material not yet used.

## Gathering

In the editor, open **Gathering spots** and add one: what it gives, how long it takes, an optional
tool and requirement, how often it can be gathered and when it is back, and a picture for when it is
empty. Then give an NPC the spot in its **Gathering spot** field and place it on a map.

Players talk to it. A bar shows the time, and the items arrive when it is full, until the spot is
empty or they move or are hit. One player gathers from a spot at a time: whoever started first.
Another is told it is in use. A full bag takes nothing and does not wear the spot. Whether a spot is
empty is not saved: after a server restart every spot is full again.

## Professions

In the editor, open **Professions** and add one, such as smithing: its highest level and what each
level costs. A recipe or a gathering spot may name a profession, the level it needs and the
experience it gives. Characters start every profession at level 1 and get better by doing: only an
attempt that succeeds teaches, and something five or more levels below them teaches nothing. The
crafting window shows the level and how far the next one is. A game has at most eight professions,
and levels are saved with the character.

## Scripts and modules

The event command **Open crafting** opens a crafting place for the player, so a book or a campfire in
the world can be one. From code, `CraftingSystem.Open` does the same, and `rpg.craft` and
`rpg.craft_stop` are the commands the built-in window sends.

## Agents

`talk` to the crafting place, then `craft`, with a count to make several; `craft` `stop` ends a run.
`observe` lists the recipes and what is being made.

## Cost

Nothing runs for a player without an open crafting place. An open one costs a few distance and state
checks each tick, and so does a running job. Making something is one pass over the bag per material,
tool and result.
