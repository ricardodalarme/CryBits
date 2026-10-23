---
name: monogame-input
description: MonoGame input for the CryBits migration: Keyboard/Mouse state polling (keys enum, pressed/released edges), mouse position/wheel, text input; plus how to wire input inside Avalonia editors (AvaloniaInside.MonoGame does NOT forward input).
license: MIT
---

# MonoGame Input

SFML used event-driven input (`Keyboard`, `Mouse`, `TextEntered`, `MouseWheelScrolled`, focus events). MonoGame uses **state polling**.

## Core polling

```csharp
using Microsoft.Xna.Framework.Input;

KeyboardState kb = Keyboard.GetState();
bool down = kb.IsKeyDown(Keys.W);                 // held
bool up = kb.IsKeyUp(Keys.W);

MouseState ms = Mouse.GetState();
int mx = ms.X; int my = ms.Y;                     // pixels, top-left origin
bool left = ms.LeftButton == ButtonState.Pressed;
int wheel = ms.ScrollWheelValue;                  // cumulative; diff vs previous to get delta
```

## Edge detection (pressed this frame)

MonoGame has no "just pressed" callback. Track previous state:

```csharp
private KeyboardState _prevKb;
private MouseState _prevMouse;

bool JustPressed(Keys key) => kb.IsKeyDown(key) && _prevKb.IsKeyUp(key);
bool JustClicked(string button) =>
    current.LeftButton == ButtonState.Pressed && previous.LeftButton == ButtonState.Released;
```
This is exactly what CryBits' `InputManager` needs to reproduce (it currently hooks SFML events).

## Focus handling

SFML had `LostFocus`/`GainedFocus`. MonoGame Game exposes `Game.IsActive` (bool, true when window has focus). For editors running in Avalonia, window focus is managed by Avalonia (`TopLevel.Activated`/`Deactivated`).

## Text entry (Iguina text inputs)

MonoGame has no text event. To feed Iguina's `IInputProvider.GetTextInput()` (the chat box), you must capture text via a keyboard hook, OR (recommended) override the key handling in the game:
- Use `TextInputExt` from MonoGame.Extended (external) — NOT part of core MonoGame.
- Core-only approach: map `Keys` to chars manually for A-Z/0-9 (like `MonoGameInput` demo: `ConvertKeyToChar`), and use modifier state.
In the **editors**, Avalonia gives real text input events (`OnTextInput`) — prefer Avalonia events there (see `avalonia-monogame-editors`).

## Mouse cursor visibility

`IsMouseVisible = true;` on the Game (shown over MonoGame's window). In editors, Avalonia owns the cursor.

## Editor (AvaloniaInside.MonoGame) input rules

- `MonoGameControl` does **not** forward pointer/keyboard to the hosted game. `Keyboard.GetState()`/`Mouse.GetState()` inside an editor-hosted game return stale/empty data.
- In editors, route **Avalonia** pointer/keyboard events (`PointerPressed`, `PointerMoved`, `PointerReleased`, `KeyDown`) into editor code — the map/tile editors already do this on their `Image` controls; keep that pattern on the hosted surface.
- Compute tile coordinates in Avalonia space (`e.GetPosition(control)`) and map to world via the same view-matrix math the game uses.

## Where to read

- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/input/HowTo_DetectKeyPress.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/input/index.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/whatis/input/index.md`