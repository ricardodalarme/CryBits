#!/usr/bin/env python3
"""Writes the frame sheets of the sample's visual effects. No outside art."""
import math, pathlib, random, struct, zlib

SIZE = 24
FRAMES = 6
out = pathlib.Path(__file__).resolve().parent.parent / "assets" / "textures"


def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


def save(name, pixel):
    """One row of frames; pixel(frame, x, y) gives (r, g, b, a) around the middle of a frame."""
    rows = bytearray()
    for y in range(SIZE):
        rows.append(0)
        for x in range(SIZE * FRAMES):
            frame = x // SIZE
            rows += bytes(pixel(frame, x % SIZE - SIZE / 2 + 0.5, y - SIZE / 2 + 0.5))
    (out / name).write_bytes(
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE * FRAMES, SIZE, 8, 6, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(bytes(rows), 9))
        + chunk(b"IEND", b"")
    )
    print(out / name)


rng = random.Random(7)
ragged = [[rng.uniform(-1.6, 1.6) for _ in range(16)] for _ in range(FRAMES)]


def blast(frame, x, y):
    """A ball of flame that swells, then breaks open and thins out."""
    edge = 5 + frame * 1.3 + ragged[frame][int((math.atan2(y, x) + math.pi) / math.tau * 16) % 16]
    hole = max(0, frame - 2) * 3.0
    distance = math.hypot(x, y)
    if distance > edge or distance < hole:
        return (0, 0, 0, 0)
    depth = distance / edge
    color = (255, 244, 180) if depth < 0.45 else (255, 156, 40) if depth < 0.75 else (206, 62, 24)
    return (*color, (255, 255, 255, 220, 170, 100)[frame])


save("effect-blast.png", blast)
