#!/usr/bin/env python3
"""Writes the StarterGame audio files: music, ambient loops, weather and steps. No outside audio."""
import math
import pathlib
import random
import struct
import wave

RATE = 22050
OUT = pathlib.Path(__file__).resolve().parent.parent / "assets" / "audio"


def save_wav(name: str, samples: list[float], folder: pathlib.Path = OUT) -> None:
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / name
    with wave.open(str(path), "wb") as wav:
        wav.setnchannels(1)
        wav.setsampwidth(2)
        wav.setframerate(RATE)
        frames = bytearray()
        for s in samples:
            clamped = max(-0.95, min(0.95, s))
            frames += struct.pack("<h", int(clamped * 32767))
        wav.writeframes(bytes(frames))
    print(f"{path} ({len(samples)} frames)")


def lowpass(data: list[float], alpha: float) -> list[float]:
    out = [0.0] * len(data)
    acc = 0.0
    for i, x in enumerate(data):
        acc += alpha * (x - acc)
        out[i] = acc
    return out


def seamless(data: list[float], fade: int = 1200) -> list[float]:
    n = len(data)
    fade = min(fade, n // 4)
    out = list(data)
    for i in range(fade):
        t = i / fade
        out[i] = data[i] * t + data[n - fade + i] * (1.0 - t)
    return out[: n - fade]


def make_music_village() -> list[float]:
    # Gentle warm C-major pentatonic plucked motif over a soft fifth drone (4s seamless loop).
    n = RATE * 4
    notes = [261.63, 293.66, 329.63, 392.00, 440.00, 392.00, 329.63, 293.66]
    step = n // len(notes)
    out = [0.0] * n
    for i in range(n):
        t = i / RATE
        idx = (i // step) % len(notes)
        local = (i % step) / RATE
        freq = notes[idx]
        env = math.exp(-local * 4.5) * min(1.0, local / 0.015)
        melody = (math.sin(2 * math.pi * freq * t) + 0.35 * math.sin(4 * math.pi * freq * t)) * env * 0.22
        drone = (math.sin(2 * math.pi * 130.81 * t) * 0.08 + math.sin(2 * math.pi * 196.00 * t) * 0.05)
        out[i] = melody + drone
    return out


def make_music_cave() -> list[float]:
    # Deep dark cavern A-minor drone with slow hollow bell tones (4s seamless loop).
    n = RATE * 4
    notes = [220.00, 261.63, 246.94, 196.00]
    step = n // len(notes)
    out = [0.0] * n
    for i in range(n):
        t = i / RATE
        idx = (i // step) % len(notes)
        local = (i % step) / RATE
        freq = notes[idx]
        env = math.exp(-local * 2.6) * min(1.0, local / 0.03)
        bell = (math.sin(2 * math.pi * freq * t) + 0.25 * math.sin(6 * math.pi * freq * t)) * env * 0.16
        drone = math.sin(2 * math.pi * 55.0 * t) * 0.14 + math.sin(2 * math.pi * 82.41 * t) * 0.07
        out[i] = bell + drone
    return out


def make_ambient_wind() -> list[float]:
    rng = random.Random(103)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(int(RATE * 2.6))]
    soft = lowpass(lowpass(raw, 0.045), 0.045)
    out = [soft[i] * (0.35 + 0.2 * math.sin(2 * math.pi * i / len(soft))) for i in range(len(soft))]
    return seamless(out, 2200)


def make_ambient_cave() -> list[float]:
    rng = random.Random(104)
    n = int(RATE * 2.6)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    hum = lowpass(lowpass(raw, 0.025), 0.025)
    out = [hum[i] * 0.30 for i in range(n)]
    # Add two subtle water drips inside the loop.
    for start in (int(RATE * 0.6), int(RATE * 1.7)):
        for j in range(int(RATE * 0.14)):
            if start + j < n:
                t = j / RATE
                freq = 750.0 + 900.0 * t
                out[start + j] += math.sin(2 * math.pi * freq * t) * math.exp(-t * 28.0) * 0.18
    return seamless(out, 2200)


def make_weather_rain() -> list[float]:
    rng = random.Random(105)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(int(RATE * 2.1))]
    filtered = lowpass(raw, 0.22)
    out = [s * 0.28 for s in filtered]
    return seamless(out, 2000)


def make_weather_thunder() -> list[float]:
    rng = random.Random(106)
    n = int(RATE * 1.4)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    rumble = lowpass(lowpass(raw, 0.05), 0.04)
    out = []
    for i in range(n):
        t = i / RATE
        attack = min(1.0, t / 0.04)
        decay = math.exp(-t * 2.2)
        crack = math.exp(-t * 14.0) * raw[i] * 0.18
        out.append((rumble[i] * 1.8 * attack + crack) * decay)
    return out


def make_step_grass() -> list[float]:
    rng = random.Random(107)
    n = int(RATE * 0.11)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    soft = lowpass(raw, 0.16)
    return [soft[i] * math.sin(math.pi * i / n) * 0.55 for i in range(n)]


def make_step_stone() -> list[float]:
    rng = random.Random(108)
    n = int(RATE * 0.11)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    out = []
    for i in range(n):
        t = i / RATE
        tap = math.sin(2 * math.pi * 420.0 * t) * math.exp(-t * 48.0) * 0.35
        grit = raw[i] * math.exp(-t * 35.0) * 0.25
        out.append(tap + grit)
    return out


def make_step_wood() -> list[float]:
    rng = random.Random(109)
    n = int(RATE * 0.11)
    raw = [rng.uniform(-1.0, 1.0) for _ in range(n)]
    out = []
    for i in range(n):
        t = i / RATE
        thud = math.sin(2 * math.pi * 165.0 * t) * math.exp(-t * 36.0) * 0.45
        creak = raw[i] * math.exp(-t * 45.0) * 0.12
        out.append(thud + creak)
    return out


def make_cue(tones: list[float], seconds: float, decay: float, noise: float = 0.0) -> list[float]:
    # A short combat cue: tones played one after the other, with optional noise.
    rng = random.Random(7)
    n = int(RATE * seconds)
    out = [0.0] * n
    step = max(1, n // len(tones))
    for i in range(n):
        freq = tones[min(len(tones) - 1, i // step)]
        local = (i % step) / RATE
        env = math.exp(-local * decay) * min(1.0, local / 0.004)
        out[i] = (math.sin(2 * math.pi * freq * i / RATE) * 0.35 + rng.uniform(-1, 1) * noise) * env
    return out


# The sound board loads these by name from the game's own audio folder.
CUES = OUT.parent.parent / "audio"
save_wav("miss.wav", lowpass(make_cue([180.0], 0.16, 18.0, 0.5), 0.25), CUES)
save_wav("block.wav", make_cue([240.0, 190.0], 0.14, 40.0, 0.2), CUES)
save_wav("shield.wav", make_cue([523.25, 783.99], 0.18, 16.0), CUES)
save_wav("immune.wav", make_cue([130.81, 130.81], 0.2, 22.0), CUES)
save_wav("heal.wav", make_cue([392.00, 523.25, 659.25], 0.3, 10.0), CUES)

save_wav("music-village.wav", make_music_village())
save_wav("music-cave.wav", make_music_cave())
save_wav("ambient-wind.wav", make_ambient_wind())
save_wav("ambient-cave.wav", make_ambient_cave())
save_wav("weather-rain.wav", make_weather_rain())
save_wav("weather-thunder.wav", make_weather_thunder())
save_wav("step-grass.wav", make_step_grass())
save_wav("step-stone.wav", make_step_stone())
save_wav("step-wood.wav", make_step_wood())

# Spell casts: assets the spell definitions name.
save_wav("spell-fire.wav", lowpass(make_cue([220.0, 165.0, 110.0], 0.35, 8.0, 0.6), 0.3))
save_wav("spell-holy.wav", make_cue([523.25, 659.25, 783.99, 1046.5], 0.5, 6.0))
save_wav("spell-wind.wav", lowpass(make_cue([330.0, 440.0], 0.3, 9.0, 0.8), 0.15))
