"""Draws the footbridge of the village (own work, not from the pack): python3 tools/make_bridge_art.py"""
import pathlib, struct, zlib

OUT = pathlib.Path(__file__).resolve().parent.parent / "assets/textures/tiles-bridge.png"

OUTLINE, PLANK, LIGHT, DARK, RAIL = (36, 24, 20), (150, 98, 52), (182, 128, 72), (116, 72, 38), (92, 56, 32)


def deck(x, y, south):
    rail = y if not south else 15 - y
    if rail in (0, 3):
        return OUTLINE
    if rail in (1, 2):
        return LIGHT if x % 8 == 3 else RAIL
    if x % 4 == 3:
        return DARK
    return LIGHT if (x + y) % 7 == 0 else PLANK


def stairs(x, y, rises_east):
    up = x if rises_east else 15 - x
    if up % 4 == 0:
        return OUTLINE
    step = up // 4
    base = [DARK, DARK, PLANK, LIGHT][step]
    return LIGHT if up % 4 == 1 and step < 3 else base


# Left to right: the north plank, the south plank, stairs up to the east, stairs up to the west.
TILES = [
    lambda x, y: deck(x, y, False),
    lambda x, y: deck(x, y, True),
    lambda x, y: stairs(x, y, True),
    lambda x, y: stairs(x, y, False),
]


def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


raw = b"".join(
    b"\0" + bytes(v for tile in TILES for x in range(16) for v in (*tile(x, y), 255)) for y in range(16))
OUT.write_bytes(
    b"\x89PNG\r\n\x1a\n"
    + chunk(b"IHDR", struct.pack(">IIBBBBB", 16 * len(TILES), 16, 8, 6, 0, 0, 0))
    + chunk(b"IDAT", zlib.compress(raw, 9))
    + chunk(b"IEND", b""))
