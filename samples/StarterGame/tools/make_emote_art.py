"""Draws the balloons of the gestures (own work, not from the pack): python3 tools/make_emote_art.py"""
import pathlib, struct, zlib

OUT = pathlib.Path(__file__).resolve().parent.parent / "assets/textures"
C = {'.': (0, 0, 0, 0), 'k': (36, 24, 20, 255), 'w': (250, 246, 232, 255), 'r': (200, 60, 60, 255),
     'y': (232, 180, 56, 255), 'b': (70, 110, 200, 255)}


def png(path, rows):
    raw = b''.join(b'\0' + bytes(v for ch in r for v in C[ch]) for r in rows)

    def chunk(t, d):
        return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d))

    path.write_bytes(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', 16, 16, 8, 6, 0, 0, 0))
                     + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))


def balloon(icon):
    assert len(icon) == 9 and all(len(r) == 10 for r in icon)
    rows = ['................', '..kkkkkkkkkkkk..', '.kwwwwwwwwwwwwk.']
    rows += ['.kw' + r + 'wk.' for r in icon]
    rows += ['..kkkkwwkkkkkk..', '.....kwk........', '......k.........', '................']
    return rows


ICONS = {
    'wave': ['..........', '..k.k.k...', '..kykyk.k.', '..kykykkyk', '..kyyyykyk',
             '..kyyyyyk.', '...kyyyk..', '....kkk...', '..........'],
    'heart': ['..........', '.rr....rr.', 'rrrr..rrrr', 'rrrrrrrrrr', 'rrrrrrrrrr',
              '.rrrrrrrr.', '..rrrrrr..', '....rr....', '..........'],
    'laugh': ['..kkkkkk..', '.kyyyyyyk.', 'kykyyyykyk', 'kyyyyyyyyk', 'kykkkkkkyk',
              'kyykrrkyyk', '.kyykkyyk.', '..kkkkkk..', '..........'],
    'ask': ['...bbbb...', '..bb..bb..', '......bb..', '.....bb...', '....bb....',
            '....bb....', '..........', '....bb....', '..........'],
    'rest': ['.....kkkk.', '.......k..', '......k...', '.....kkkk.', 'kkk.......',
             '..k.......', '.k........', 'kkk.......', '..........'],
}
for name, icon in ICONS.items():
    png(OUT / f'emote-{name}.png', balloon(icon))
