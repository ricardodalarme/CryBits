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
| Materials | 1 to 8 items used up. Add the currency item to make it cost money |
| Tools | Up to 8 items the player must carry, or wear one of; they stay |
| Results | 1 to 8 items the player receives |
| Time (ticks) | How long one takes (30 ticks = 1 second); zero makes it at once |
| Chance to succeed (%) | How often it works |
| Failure keeps materials | When off, a failed attempt uses the materials up |
| Making requires | Conditions, such as a level or a quest |

The content check warns about a recipe that gives back more of a material than it uses.

A game without recipes and crafting places shows nothing of this.

## What players do

Talk to the crafting place, or press **H** anywhere for the recipes that need no place. Click a
recipe to choose it, then click it again or press **Make**. **-** and **+** set how many to make; they
are made one after another, with a progress bar, and **Stop** ends the run. Moving, being hit,
closing the window or losing the connection ends it too. The window lists each material and tool with
what the player has, and says which are missing. It closes when the player walks away from the place.

## Nothing is lost

Each item made takes its materials and gives its results in one step, when its time is up. If the
materials are not all there, or the results do not fit in the bag, nothing is taken. An interrupted run
keeps what is already made and every material not yet used.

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
