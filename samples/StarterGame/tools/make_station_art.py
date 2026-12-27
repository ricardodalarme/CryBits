"""Draws the crafting places and gathering spots of the sample (own work, not from the pack): python3 tools/make_station_art.py"""
import pathlib, struct, zlib

OUT = pathlib.Path(__file__).resolve().parent.parent / "assets/sprites"

# 16x16 pictures, one character per pixel. A character sheet is 3 frames by 4 directions, all the same here.
C = {'.': (0, 0, 0, 0), 'k': (36, 24, 20, 255), 'd': (78, 80, 90, 255), 'g': (128, 132, 140, 255),
     'G': (190, 196, 206, 255), 'b': (138, 86, 43, 255), 'B': (176, 116, 60, 255), 'v': (96, 176, 92, 255),
     'V': (170, 228, 120, 255), 'r': (214, 96, 48, 255), 'y': (240, 196, 72, 255)}
e = '.' * 16

anvil = [e] * 4 + [
    '..kkkkkkkkkkkkk.',
    '.kGGGGGGGGGGGGGk',
    'kgggggggggggggk.',
    '.kkkkgggggkkkk..',
    '.....kgggk......',
    '.....kdddk......',
    '....kgggggk.....',
    '...kdddddddk....',
    '...kkkkkkkkk....',
    '....kBBBBBk.....',
    '....kbbbbbk.....',
    '....kkkkkkk.....',
]
cauldron = [e] * 2 + [
    '.......V........',
    '....V......V....',
    '......V.........',
    '..kkkkkkkkkkkk..',
    '.kvvVvvvvVvvvvk.',
    '.kkkkkkkkkkkkkk.',
    'kddgggddddddddk.',
    'kdgGgdddddddddk.',
    'kddgddddddddddk.',
    '.kdddddddddddk..',
    '..kkdddddddkk...',
    '.kbkrkkyrkkkbk..',
    '.kk.ryrryr..kk..',
    e,
]


bones = [e] * 7 + [
    '......kkkk......',
    '.....kGGGGk.....',
    '.....kGkGkk.....',
    '......kGGk......',
    '.kk..kkkkkk..kk.',
    'kGGkkGGGGGGkkGGk',
    '.kGGGGkkkkGGGGk.',
    '.kkGGGGGGGGGGkk.',
    'kGGk.kkkkkk.kGGk',
]
bones_empty = [e] * 14 + ['...gg......g....', '.g....ggg....gg.']
nest = [e] * 4 + [
    'G......G......G.',
    '.G.....G.....G..',
    '..G..kkkkk..G...',
    '...GkdddddkG....',
    '..kkdGdddGdkk...',
    'GGkddrdddrddkGG.',
    '..kddddddddkk...',
    '..kdGdGddGdGk...',
    '...GkdddddkG....',
    '..G..kkkkk..G...',
    '.G.....G.....G..',
    e,
]
nest_empty = [e] * 4 + [
    'G......G......G.',
    '.G.....G.....G..',
    '..G....G....G...',
    '...G...G...G....',
    '....G.....G.....',
    'GGG...ggg...GGG.',
    '....G.....G.....',
    '...G...G...G....',
    '..G....G....G...',
    '.G.....G.....G..',
    e,
    e,
]


def png(path, rows):
    assert len(rows) == 16 and all(len(r) == 16 for r in rows), path
    raw = b''.join(b'\0' + bytes(v for ch in row * 3 for v in C[ch]) for row in rows * 4)

    def chunk(t, d):
        return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d))

    path.write_bytes(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', 48, 64, 8, 6, 0, 0, 0))
                     + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))


png(OUT / 'anvil.png', anvil)
png(OUT / 'cauldron.png', cauldron)
png(OUT / 'bones.png', bones)
png(OUT / 'bones_empty.png', bones_empty)
png(OUT / 'spider_nest.png', nest)
png(OUT / 'spider_nest_empty.png', nest_empty)
