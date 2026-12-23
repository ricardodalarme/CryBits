#!/usr/bin/env python3
"""Writes the fog picture of the sample: soft noise that tiles without a seam. No outside art."""
import pathlib, random, struct, zlib

SIZE = 128
out = pathlib.Path(__file__).resolve().parent.parent / "assets" / "textures" / "fog.png"


def noise(cells, seed):
    rng = random.Random(seed)
    grid = [[rng.random() for _ in range(cells)] for _ in range(cells)]

    def at(x, y):
        fx, fy = x * cells / SIZE, y * cells / SIZE
        ix, iy = int(fx), int(fy)
        tx, ty = fx - ix, fy - iy
        tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
        a = grid[iy % cells][ix % cells] * (1 - tx) + grid[iy % cells][(ix + 1) % cells] * tx
        b = grid[(iy + 1) % cells][ix % cells] * (1 - tx) + grid[(iy + 1) % cells][(ix + 1) % cells] * tx
        return a * (1 - ty) + b * ty

    return at


layers = [(noise(4, 1), 0.6), (noise(8, 2), 0.3), (noise(16, 3), 0.1)]
rows = bytearray()
for y in range(SIZE):
    rows.append(0)
    for x in range(SIZE):
        value = sum(at(x, y) * weight for at, weight in layers)
        alpha = max(0, min(255, int((value - 0.25) * 2 * 255)))
        alpha = alpha // 32 * 32  # flat steps, to sit with pixel art
        rows += bytes((200, 208, 220, alpha))


def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


out.write_bytes(
    b"\x89PNG\r\n\x1a\n"
    + chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 6, 0, 0, 0))
    + chunk(b"IDAT", zlib.compress(bytes(rows), 9))
    + chunk(b"IEND", b"")
)
print(out)
