# W8-F — Audio and Input

**Branch:** `feat/w8-f-audio-input` · **Worktree:** `.slim/worktrees/w8-f-audio-input`

## Scope

Create `CryBits.Audio`, `CryBits.Audio.MonoGame`, and `CryBits.Input`
(orchestrator scaffolds projects/solution/packages), plus tests.

W8-B must be merged. Do not edit the solution, props, packages, docs, or other
projects.

## Audio

`CryBits.Audio` is backend-agnostic:

```csharp
public readonly record struct SoundHandle(int Value);
public readonly record struct MusicHandle(int Value);

public interface IAudioBackend
{
    SoundHandle LoadSound(AssetId asset, ReadOnlySpan<byte> bytes);
    MusicHandle LoadMusic(AssetId asset, ReadOnlySpan<byte> bytes);
    void Play(SoundHandle sound, AudioPlaybackOptions options);
    void PlayMusic(MusicHandle music, float volume, bool loop);
    void StopMusic();
    void StopAll();
    void SetMasterVolume(float volume);
    void Update();
    void Dispose();
}
```

- `AudioPlaybackOptions`: volume, pan, pitch, loop, max concurrent instances.
- Pooled instances: a fixed channel budget; a new sound reuses the oldest
  non-looping instance instead of allocating unboundedly.
- Missing asset -> silent with a diagnostic; never throws in the game loop.
- No SFML; MonoGame backend uses `SoundEffect`/`SoundEffectInstance`, `Song` +
  `MediaPlayer` for music.
- Content activation disposes removed assets and loads new ones off-thread;
  playback state survives a revision switch when the asset still exists.

## Input

`CryBits.Input` defines action maps, not raw keys:

```csharp
public enum InputAction { MoveUp, MoveDown, MoveLeft, MoveRight, Attack, Interact, ... }

public interface IInputSource
{
    bool IsDown(InputAction action);
    bool WasPressed(InputAction action);
    bool WasReleased(InputAction action);
    int MouseX { get; }
    int MouseY { get; }
    int WheelDelta { get; }
    bool IsTextInputFocused { get; }
}
```

- Bindings are data (keyboard, mouse, gamepad), loaded from content/config.
- `CryBits.Input` exposes neutral action state only (`InputSample`). The
  focus-aware merging router lives in `CryBits.Client.Runtime.Input` (ADR-041)
  and produces `InputFrame`; `CryBits.Input` must not reference client runtime
  types.
- MonoGame backend samples `Keyboard.GetState`/`Mouse.GetState`/`GamePad` once
  per frame; edges are computed against the previous sample, not per call.
- No SFML; no `Iguina` input.

## Tests

- Audio: pool reuse, oldest-instance eviction, loop vs one-shot, volume/pan/pitch
  clamping, missing asset silence, disposal on content switch, backend fake
  records calls.
- Input: action mapping, pressed/released edges across frames, focus
  suppression, gamepad deadzone, binding reload, no double-sampling.
- No SFML/Iguina references; architecture tests pass.

## Acceptance

```bash
dotnet build src/CryBits.Audio.MonoGame/CryBits.Audio.MonoGame.csproj -c Debug --nologo
dotnet test tests/CryBits.Client.Tests -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(audio): add backend-agnostic sound and music pools`
2. `feat(audio): add monogame audio backend`
3. `feat(input): add action maps and focus-aware routing`

Each body references `Refs: W8-F`.

## W8-A handoff

- The focus-aware router and `InputFrame` live in `Client.Runtime.Input`
  (ADR-041); this project exposes neutral samples/action maps.
- Audio/UI event consumers bind to `ClientRuntime`'s `ClientEventStream`
  (ADR-044).
- MonoGame 3.8.6 is the pinned runtime (ADR-043); sequence the package/solution
  change after the lane that currently owns the shared build files merges.
