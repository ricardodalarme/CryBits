#!/usr/bin/env python3
"""Writes the starter game's sounds and music. Deterministic: run it again for the same bytes."""
import math
import random
import struct
import wave
from pathlib import Path

RATE = 22050
HERE = Path(__file__).parent
NOISE = random.Random(7)


def save(name, samples):
    with wave.open(str(HERE / f"{name}.wav"), "wb") as out:
        out.setnchannels(1)
        out.setsampwidth(2)
        out.setframerate(RATE)
        out.writeframes(b"".join(struct.pack("<h", int(max(-1, min(1, s)) * 32000)) for s in samples))


def tone(start, end, seconds, volume=0.4, shape="square", noise=0.0):
    count = int(seconds * RATE)
    phase = 0.0
    out = []
    for i in range(count):
        t = i / count
        phase += (start + (end - start) * t) / RATE
        wave_ = {
            "square": 1.0 if phase % 1 < 0.5 else -1.0,
            "triangle": 4 * abs(phase % 1 - 0.5) - 1,
            "sine": math.sin(2 * math.pi * phase),
        }[shape]
        wave_ = wave_ * (1 - noise) + NOISE.uniform(-1, 1) * noise
        # A few milliseconds of attack avoids a click; the rest fades out.
        out.append(wave_ * volume * min(1.0, i / 90) * (1 - t))
    return out


def hz(note):
    return 440.0 * 2 ** ((note - 69) / 12)


def notes(sequence, seconds, **kw):
    return [s for note in sequence for s in tone(hz(note), hz(note), seconds, **kw)]


def music():
    # Eight bars in C at 96 beats a minute: a soft bass and a plucked melody.
    beat = 60 / 96
    chords = [(48, [72, 76, 79, 76]), (45, [72, 76, 81, 76]), (41, [72, 77, 81, 77]), (43, [71, 74, 79, 74])]
    out = []
    for bar, (bass, melody) in enumerate(chords * 2):
        low = notes([bass, bass + 7, bass + 12, bass + 7], beat, volume=0.22, shape="triangle")
        line = melody if bar < 4 else melody[::-1]
        high = notes(line, beat, volume=0.10, shape="triangle")
        out += [a + b for a, b in zip(low, high)]
    return out


save("click", tone(700, 900, 0.05, 0.25, "triangle"))
save("swing", tone(500, 150, 0.12, 0.25, "triangle", noise=0.7))
save("hit", tone(260, 80, 0.12, 0.45, noise=0.45))
save("hurt", tone(220, 110, 0.22, 0.4))
save("kill", tone(300, 40, 0.35, 0.4, noise=0.6))
save("pickup", notes([76, 83], 0.07, volume=0.3, shape="triangle"))
save("coin", notes([88, 95], 0.09, volume=0.22))
save("levelup", notes([72, 76, 79, 84, 88], 0.11, volume=0.3))
save("death", notes([64, 60, 55, 48], 0.22, volume=0.35, shape="triangle"))
save("music", music())
