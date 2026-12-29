---
name: making-demo-game
description: Designs, builds, plays and polishes the CryBits sample and demo game in samples/StarterGame using only public tools and API. Use when creating sample content, maps, quests or art lists, playtesting, or checking that the engine is ready for game makers.
---

# Making the demo game

The demo is the engine's proof. Build it as a customer would: editor, MCP Make tools, scripts
and modules. Never edit `src/` to make the demo work. A missing feature or a confusing step
becomes a ticket. Those tickets are half of the value.

The engine ships as binaries and game makers bring their own assets. Keep the demo small, with
few assets: it shows what the engine does and is not a full game.

## Grow it in steps

1. **Slice** (E02-01): two maps, one class, two NPC kinds, six items, one shop.
2. **Each finished feature** adds one example here in the same lane.
3. **Demo** (E18): thirty minutes with a beginning, a goal, a boss and a reason to bring a
   friend.

## Good content

- Teach one thing at a time by playing, not by reading.
- The first fight in two minutes, the first reward in three, the first level in five.
- Numbers come from the content files. Check the intended curve with a simulated playthrough.
- Every action has an animation, a sound and a number or message.
- One art style and one tile size. Mixed asset packs look unfinished.
- English and Portuguese from the start.

## Licences

Use CC0, or art made for the project. Keep concise source and licence information in the
sample's `README.md`; local authoring tools live in `.work/samples/StarterGame/tools/`.
Never use art from commercial games or RPG Maker's own packs.

## Playtest

```text
- [ ] New account, new character, main quest to the end
- [ ] Two players: party, trade, instance, chat
- [ ] Die, disconnect in a fight, log out in a shop, restart the server
- [ ] Full bag, no gold, wrong level, spam every button
- [ ] 1280x720 and 2560x1440, both languages, gamepad
- [ ] 150 ms delay and 5% loss
- [ ] Count items and gold before and after
```

Look at pictures of each screen and ask what a new player would not understand. Record
problems as steps, expected, seen, with the recording. Ask a person to play before calling it
finished: an agent can prove that it works, not that it is fun.
