---
name: monogame-audio
description: MonoGame audio for the CryBits migration: SoundEffect vs SoundEffectInstance, playing/looping/stopping, volume/pitch/pan, Song + MediaPlayer for music, loading via content pipeline, and SFML parity notes.
license: MIT
---

# MonoGame Audio

SFML used `Sound(SoundBuffer)` for effects and `Music` for streaming music. MonoGame splits these into `SoundEffect`/`SoundEffectInstance` (short effects) and `Song` + `MediaPlayer` (music).

## Sound effects

```csharp
using Microsoft.Xna.Framework.Audio;

// Load via content pipeline (recommended; supports wav/mp3):
SoundEffect effect = Content.Load<SoundEffect>("sounds/attack");

// One-shot:
effect.Play();                       // returns a SoundEffectInstance at bound volume

// Precise control (loop, volume, pitch, stop) — use an instance:
var instance = effect.CreateInstance();
instance.IsLooped = true;
instance.Volume = 0.5f;              // 0..1
instance.Pitch = 0f;                 // -1..1
instance.Pan = 0f;                   // -1(left)..1(right)
instance.Play();
// ...
instance.Stop();
```

Runtime-loading parity (no content pipeline): `SoundEffect.FromStream(Stream stream, _wav, ..., milliseconds, loop, 0.5f)` works for **WAV** streams only.

## Cue-equivalent for CryBits `AudioManager`

Mimic the current `Dictionary<string, Sound>` API with a `Dictionary<string, SoundEffect>` cache; `PlaySound(name, loop=false)`:
```csharp
if (!Sounds.TryGetValue(name, out var sfx)) return;
if (loop) { var inst = sfx.CreateInstance(); inst.IsLooped = true; inst.Volume = ...; inst.Play(); }
else sfx.Play();
```
Keep a small pool/collection of launched `SoundEffectInstance`s if you need `IsPlaying`/`StopAll` parity (`instance.State` for playing state: enum `SoundState.Playing/Paused/Stopped`).

## Music — Song + MediaPlayer

```csharp
using Microsoft.Xna.Framework.Media;

Song song = Content.Load<Song>("music/town");     // ONLY via content pipeline
MediaPlayer.Play(song);
MediaPlayer.Volume = 0.2f;            // SFML volume 20 -> 0.2
MediaPlayer.IsLooped = true;
MediaPlayer.Pause(); / MediaPlayer.Resume(); / MediaPlayer.Stop();
MediaState state = MediaPlayer.State;  // Playing/Paused/Stopped
MediaPlayer.IsRepeating = true;
```

Notes for cryBits `AudioManager.PlayMusic/StopMusic/CurrentMusicName`:
- Track `CurrentMusicName` yourself (MediaPlayer has no name concept).
- `StopMusic()` -> `MediaPlayer.Stop()`; the `CurrentMusicDevice?.Dispose()` equivalent is `song.Dispose()` if you own it (pipeline-loaded = do not dispose; if created otherwise, dispose after Stop).
- Only ONE song plays at a time via MediaPlayer (matches SFML single-`Music` model).

## Format reality-check

- SFML loaded `.ogg`/`.wav` at runtime from loose files. MonoGame loads audio **only** from content pipeline (or streaming WAV via `FromStream`).
- For CryBits: convert `.ogg` sfx/music to `.wav` (sfx) / `.mp3` or `.ogg` (music) and route through the content pipeline; or keep `.wav` raw and use `SoundEffect.FromStream` for effects. Music cannot be loaded from raw runtime files — it must be a `Song` from pipeline.
- Verify importer names against the MonoGame version's docs (`articles/getting_to_know/whatis/content_pipeline/CP_StdImpsProcs.md`).

## Caveats

- `MediaPlayer` is static and single-song; volume is global — match `Options.Instance.Sounds/Musics` toggles by gating calls.
- `SoundEffect` disposal: dispose instances you CreateInstance()d; pipeline-loaded sounds are managed.
- Concurrency: create instances for overlapping effects (SFML allowed multiple Sprites; MonoGame instances give you that control).

## Where to read

- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/audio/HowTo_PlayASound.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/audio/HowTo_PlayASong.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/audio/HowTo_LoopASound.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/howto/audio/HowTo_ChangePitchAndVolume.md`
- `~/Git/docs.monogame.github.io/articles/getting_to_know/whatis/audio/index.md`