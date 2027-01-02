---
title: "Classes and levels"
---

A class says what a character starts with, how it grows with each level, what levels bring and which class
it may become later. All of it is content, edited under **Definitions > Classes**.

## Growth

- **Attribute growth** takes the same rows as other modifiers. Turn on **Per level** to add the amount for
  every level above 1.
- **Stat points per level** replaces the game's rule for this class; `-1` keeps the rule.

## Experience

A class uses the first of these it has:

1. **Experience table**: comma separated totals, the first for level 2. After the last entry the table goes
   on by its last step.
2. **Experience formula**: reads `level` and `base`, for example `(level - 1) * 60`.
3. The game's curve under **Rules > Progression**.

The rules also hold the bonus for every experience from a kill, the bonus per party member and how much
experience changes with the difference between the player's level and the monster's **Level**.

## Level rewards

A reward names a level, extra stat points and effects, such as giving items or a full recovery. A reward is
paid whole or not at all. When its items do not fit in the bag it waits, the player is told once, and it is
paid as soon as there is room. It also waits across logging out. Each level's reward is paid once per
character: after a class change that starts over at level 1, rewards come again only above the old level.

## A class that opens later

To make a paladin that a knight can become at level 10:

1. Turn on **Locked**, so it is not offered to new characters.
2. Set **Parent class** to the knight and **Required level** to 10.
3. Choose whether changing **keeps the level** and whether it **resets spent stat points**. Without keeping
   the level the character starts over, with no stat points at all.
4. Give a dialogue choice, item or quest reward the effect **Change class**.

The **Reset stats** effect gives spent points back. Put a `take_item` effect before it in the same choice
to make it cost something; nothing is taken when there are no points to give back.

The sample does both with Tomas in the village.

## What the player sees

The class list shows only classes that can be picked, with their health, mana, growth and the classes they
open. The character window shows the class, level, experience still needed and the next reward. Reaching a
level shows what was gained.
