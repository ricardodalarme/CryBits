---
title: "Cutscenes"
---

A cutscene is a short scene on a time line: the camera moves, actors walk and talk, the screen
fades and titles appear. Those watching stand still until it ends or they skip it.

## Make one

1. Under Definitions, choose Cutscenes and press New.
2. Add steps under **Time line**. Each step says what happens, when it starts and how long it
   lasts, in ticks: 30 ticks are one second.
3. Watch it in the preview on the right. Choose the map it happens on. Drag the slider to any
   moment, or press Play. To move a step, pick its bar, drag the slider and press **Start it
   here** or **End it here**.
4. In an event, add the **Cutscene** command and choose your scene. The event goes on when the
   scene is over. Each character watches it once, unless you tick **Every time**.
5. Put the event on a map. Under Maps, choose the map and the **Object** tool, open the
   **Inspector** tab, pick the kind **My object**, choose your event and click a tile. Set the
   event's trigger to **Stepping on it** to play the scene when a player steps there.

The preview shows no lighting and plays no sound.

## Steps

| Step | What it does |
|---|---|
| Camera | Moves to the player, an NPC, a tile or an actor, and stays on it |
| Zoom | Brings the picture closer (over 100) or farther, from 50 to 300 |
| Shake | Shakes the picture. Players who turned shaking off see none |
| Fade | Goes to black, or comes back |
| Bars | Slides the black bars of a film in or out |
| Title | Large words with smaller ones under them |
| Dialogue | A line someone says. `{name}` is the watcher's name |
| Picture | An image on the screen, which can move and fade |
| Music, Sound | Music until the scene ends, or one sound |
| Appear, Leave | Puts an actor on stage and takes it off |
| Walk, Turn, Animate | What an actor does after it appeared |

An actor is a picture only the watchers see. It looks like a kind of NPC, or, with no kind, like
the watcher's own character. Give it a name and use that name in later steps. With **Hide the
real ones** the NPCs of that kind are not drawn while the actor is there.

## The scene itself

| Field | Meaning |
|---|---|
| Audience | The player alone, or also party members on the same map within 6 tiles |
| Unskippable | No one can skip it |
| Skip by vote | More than half of those watching must ask to skip |
| Ends when hit | Watchers can be attacked, and a hit ends the scene for them. Otherwise nothing hurts them |
| Ends at | Where the watchers stand afterwards, also after skipping or leaving the game in the middle |
