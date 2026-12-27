# Gestures and profiles

## Gestures

Players make a gesture by typing its command (`/wave`) or choosing it in the list (**G**, or the
left stick button). Everyone near sees it. It is refused while fighting, casting or watching a cutscene, and more than
once a second.

To add one, open **Definitions > Gestures** in the editor and fill in:

| Field | What it does |
|---|---|
| Name | What the list shows |
| Command | What players type after the slash |
| Balloon and sound | An effect from **Effects**, with a picture anchored above the head |
| Animation | An animation of the character's picture, such as `sit`. It lasts until the player moves, attacks or is hit. A picture without a `sit` animation is drawn lower instead |
| Conditions | What a player needs, so that a gesture can be found or bought. Empty means everyone |

A game without gestures has no list and no button.

## Profiles

Target another player and press **V** (or **Look**) to see their name, class, title, level, worn
items and a few words about them. Without a target, **V** opens your own card, where you write
those words and choose whether others see your level and equipment.

The level and equipment you hide are not listed on the card. Worn items are still drawn on the
character, so this is a choice of what the card shows, not a secret.

Scripts and modules send the same `rpg.emote_use`, `rpg.inspect` and `rpg.profile_set` commands.
