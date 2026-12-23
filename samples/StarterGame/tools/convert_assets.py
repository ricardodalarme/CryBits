#!/usr/bin/env python3
"""Rebuilds the demo art and sound from the Ninja Adventure asset pack (CC0).

    python3 -I samples/StarterGame/tools/convert_assets.py <pack folder>

<pack folder> is the unpacked download (the folder that holds LICENSE.txt). The script writes
assets/, audio/, assets.json and definitions/tilesets-*.json next to this folder. It needs only
Python and ffmpeg. The pack is downloaded data: the script reads its images and sounds and
nothing else.
"""
import json
import shutil
import struct
import subprocess
import sys
import uuid
import zlib
from pathlib import Path

GAME = Path(__file__).resolve().parent.parent
TILE = 16
SHEET_COLUMNS = 8


# ---- PNG --------------------------------------------------------------------------------------

def read_png(path):
    """Returns (width, height, RGBA bytearray) for an 8 bit or palette PNG."""
    data = Path(path).read_bytes()
    assert data[:8] == b"\x89PNG\r\n\x1a\n", path
    at, idat, palette, alpha = 8, b"", None, b""
    while at < len(data):
        size, kind = struct.unpack(">I4s", data[at:at + 8])
        body = data[at + 8:at + 8 + size]
        at += size + 12
        if kind == b"IHDR":
            width, height, depth, colour, _, _, interlace = struct.unpack(">IIBBBBB", body)
            assert interlace == 0 and (depth == 8 or colour == 3), f"{path}: unsupported PNG"
        elif kind == b"PLTE":
            palette = body
        elif kind == b"tRNS":
            alpha = body
        elif kind == b"IDAT":
            idat += body
    channels = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}[colour]
    stride = (width * channels * depth + 7) // 8
    step = max(1, channels * depth // 8)
    raw, previous, rows, at = zlib.decompress(idat), bytearray(stride), [], 0
    for _ in range(height):
        mode, line = raw[at], bytearray(raw[at + 1:at + 1 + stride])
        at += stride + 1
        for i in range(stride):
            a = line[i - step] if i >= step else 0
            b = previous[i]
            c = previous[i - step] if i >= step else 0
            if mode == 1:
                line[i] = (line[i] + a) & 255
            elif mode == 2:
                line[i] = (line[i] + b) & 255
            elif mode == 3:
                line[i] = (line[i] + (a + b) // 2) & 255
            elif mode == 4:
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                line[i] = (line[i] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        rows.append(line)
        previous = line
    out = bytearray(width * height * 4)
    for y, line in enumerate(rows):
        for x in range(width):
            o = (y * width + x) * 4
            if colour == 6:
                out[o:o + 4] = line[x * 4:x * 4 + 4]
            elif colour == 2:
                out[o:o + 4] = bytes(line[x * 3:x * 3 + 3]) + b"\xff"
            elif colour == 3:
                index = (line[x * depth // 8] >> (8 - depth - (x * depth) % 8)) & ((1 << depth) - 1)
                out[o:o + 3] = palette[index * 3:index * 3 + 3]
                out[o + 3] = alpha[index] if index < len(alpha) else 255
            elif colour == 4:
                out[o:o + 4] = bytes([line[x * 2]] * 3 + [line[x * 2 + 1]])
            else:
                out[o:o + 4] = bytes([line[x]] * 3 + [255])
    return width, height, out


class Image:
    def __init__(self, width, height, pixels=None):
        self.width, self.height = width, height
        self.pixels = pixels if pixels is not None else bytearray(width * height * 4)

    @classmethod
    def load(cls, path):
        return cls(*read_png(path))

    def crop(self, x, y, width, height):
        out = Image(width, height)
        for row in range(height):
            if 0 <= y + row < self.height:
                start = ((y + row) * self.width + x) * 4
                out.pixels[row * width * 4:(row + 1) * width * 4] = self.pixels[start:start + width * 4]
        return out

    def draw(self, other, x, y):
        """Alpha-over; the pack's art has only opaque, clear and a few shadow pixels."""
        for row in range(other.height):
            for column in range(other.width):
                if not (0 <= x + column < self.width and 0 <= y + row < self.height):
                    continue
                s = (row * other.width + column) * 4
                d = ((y + row) * self.width + x + column) * 4
                a = other.pixels[s + 3]
                if a == 0:
                    continue
                below = self.pixels[d + 3]
                if a == 255 or below == 0:
                    self.pixels[d:d + 4] = other.pixels[s:s + 4]
                    continue
                for c in range(3):
                    self.pixels[d + c] = (other.pixels[s + c] * a + self.pixels[d + c] * (255 - a)) // 255
                self.pixels[d + 3] = max(below, a)

    def bounds(self):
        used = [(i // 4 % self.width, i // 4 // self.width) for i in range(0, len(self.pixels), 4) if self.pixels[i + 3]]
        xs, ys = [u[0] for u in used], [u[1] for u in used]
        return min(xs), min(ys), max(xs) - min(xs) + 1, max(ys) - min(ys) + 1

    def save(self, path):
        def chunk(kind, body):
            return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))

        stride = self.width * 4
        raw = b"".join(b"\0" + bytes(self.pixels[y * stride:(y + 1) * stride]) for y in range(self.height))
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(b"\x89PNG\r\n\x1a\n"
                         + chunk(b"IHDR", struct.pack(">IIBBBBB", self.width, self.height, 8, 6, 0, 0, 0))
                         + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


# ---- Tilesets ---------------------------------------------------------------------------------

# Columns and rows are 16 px cells of the pack's Backgrounds/Tilesets sheets.
F, N, H, D, R = "TilesetFloor", "TilesetNature", "TilesetHouse", "TilesetDungeon", "relief/TilesetRelief"

GRASS = (F, 0, 12)
MEADOW = (F, 11, 12)
CAVE = (F, 11, 19)
SAND = (F, 1, 1)


def patch(prefix, column, row, unused=()):
    """The nine slices of a path patch: nw n ne / w c e / sw s se."""
    return {f"{prefix}_{v}{h}": (F, column + x, row + y, 1, 1, None, False)
            for y, v in enumerate("nms") for x, h in enumerate("wce") if v + h not in unused}


# name: (sheet, column, row, width, height, ground drawn under it, blocks movement)
TILESETS = {
    "nature": {
        "name": "tileset.nature.name",
        "id": "b66db0c5-7af4-59e9-9423-6ebab29262dd",
        "tiles": {
            "grass": (F, 0, 12, 1, 1, None, False),
            "tuft1": (F, 1, 12, 1, 1, None, False),
            "tuft2": (F, 2, 12, 1, 1, None, False),
            "tuft3": (F, 3, 12, 1, 1, None, False),
            "meadow": (F, 11, 12, 1, 1, None, False),
            "meadow1": (F, 12, 12, 1, 1, None, False),
            "meadow2": (F, 13, 12, 1, 1, None, False),
            **patch("path", 0, 7),
            **patch("trail", 11, 7, unused=("sw",)),
            "tree": (N, 0, 0, 2, 2, GRASS, True),
            "pine": (N, 2, 0, 2, 2, GRASS, True),
            "tree_dark": (N, 0, 0, 2, 2, MEADOW, True),
            "pine_dark": (N, 2, 0, 2, 2, MEADOW, True),
            "dead_tree": (N, 4, 0, 2, 2, MEADOW, True),
            "bush": (N, 0, 10, 1, 1, GRASS, True),
            "weed": (N, 3, 10, 1, 1, GRASS, False),
            "weed_dark": (N, 3, 10, 1, 1, MEADOW, False),
            "sunflower": (N, 0, 11, 1, 1, GRASS, False),
            "flower": (N, 3, 11, 1, 1, GRASS, False),
            "daisy": (N, 6, 11, 1, 1, GRASS, False),
            "rock": (N, 16, 8, 2, 2, MEADOW, True),
            "pebble": (N, 18, 9, 1, 1, MEADOW, True),
            "stump": (N, 0, 8, 2, 2, MEADOW, True),
        },
    },
    "buildings": {
        "name": "tileset.buildings.name",
        "id": "f32d4514-c537-56bf-8cab-a1ac217bd06e",
        "tiles": {
            "house_orange": (H, 0, 0, 4, 3, GRASS, True),
            "house_tan": (H, 8, 0, 4, 3, GRASS, True),
            "house_red": (H, 12, 0, 4, 3, GRASS, True),
            "house_shop": (H, 16, 0, 3, 3, GRASS, True),
            "house_green": (H, 19, 0, 4, 3, GRASS, True),
            "barrel": (H, 16, 13, 1, 1, GRASS, True),
            "statue": (H, 5, 17, 2, 2, GRASS, True),
        },
    },
    "cave": {
        "name": "tileset.cave.name",
        "id": "0f6a6d0e-6a43-4a44-9d55-21f39a7b7c11",
        "tiles": {
            "cave_floor": (F, 11, 19, 1, 1, None, False),
            "cave_floor1": (F, 12, 19, 1, 1, None, False),
            "cave_floor2": (F, 13, 19, 1, 1, None, False),
            "wall": (R, 5, 1, 1, 1, None, True),
            "wall_face": (R, 5, 2, 1, 1, CAVE, True),
            "boulder": (N, 16, 8, 2, 2, CAVE, True),
            "stone": (N, 18, 9, 1, 1, CAVE, True),
            "crystal_orange": (N, 0, 14, 1, 1, CAVE, True),
            "crystal_blue": (N, 1, 14, 1, 1, CAVE, True),
            "crystal_purple": (N, 2, 14, 1, 1, CAVE, True),
            "brazier": (D, 2, 2, 1, 1, CAVE, True),
            "orb_statue": (D, 3, 2, 1, 1, CAVE, True),
            "cave_mouth": (H, 3, 8, 3, 2, MEADOW, True),
        },
    },
}


def build_tilesets(pack):
    """Packs the tiles of each set into its own sheet and writes the matching definition."""
    sources, textures = {}, {}

    def source(name):
        if name not in sources:
            sources[name] = Image.load(pack / "Backgrounds" / "Tilesets" / f"{name.split('/')[-1]}.png")
        return sources[name]

    def cell(sheet, column, row, width=1, height=1):
        return source(sheet).crop(column * TILE, row * TILE, width * TILE, height * TILE)

    layout = {}
    for key, tileset in TILESETS.items():
        # Shelf packing. Cell 0 stays clear: it is a map's empty cell.
        x, y, shelf, placed = 1, 0, 1, []
        for name, (sheet, column, row, width, height, ground, blocked) in tileset["tiles"].items():
            if x + width > SHEET_COLUMNS:
                x, y, shelf = 0, y + shelf, 1
            placed.append((name, x, y, sheet, column, row, width, height, ground, blocked))
            x, shelf = x + width, max(shelf, height)
        image = Image(SHEET_COLUMNS * TILE, (y + shelf) * TILE)
        tiles = []
        for name, x, y, sheet, column, row, width, height, ground, blocked in placed:
            if ground:
                base = cell(*ground)
                for cy in range(height):
                    for cx in range(width):
                        image.draw(base, (x + cx) * TILE, (y + cy) * TILE)
            image.draw(cell(sheet, column, row, width, height), x * TILE, y * TILE)
            layout[name] = {"tileset": key, "x": x * TILE, "y": y * TILE, "w": width, "h": height, "blocked": blocked}
            for cy in range(height):
                for cx in range(width):
                    tiles.append({"index": (y + cy) * SHEET_COLUMNS + x + cx, "sourceX": (x + cx) * TILE,
                                  "sourceY": (y + cy) * TILE, "width": TILE, "height": TILE,
                                  "blocked": blocked, "flags": []})
        tiles.append({"index": 0, "sourceX": 0, "sourceY": 0, "width": TILE, "height": TILE,
                      "blocked": False, "flags": []})
        image.save(GAME / "assets" / "textures" / f"tiles-{key}.png")
        textures[key] = asset_id(f"textures/tiles-{key}.png")
        write_json(GAME / "definitions" / f"tilesets-{key}.json", {"tilesets": [{
            "id": tileset["id"], "name": tileset["name"], "texture": textures[key],
            "tileWidth": TILE, "tileHeight": TILE, "tiles": sorted(tiles, key=lambda t: t["index"])}]})
    return layout


def build_water_tileset():
    """Builds the demo's own 4x4 water autotile sheet and its tileset definition.

    The sixteen tiles follow the 16-layout mask order: north 1, east 2, south 4, west 8. Open sides
    carry a foam edge, so painting water produces the right shore whichever neighbours are water.
    """
    path = "textures/tiles-water.png"
    image = Image(4 * TILE, 4 * TILE)
    water, wave, foam = (38, 104, 170, 255), (62, 134, 199, 255), (174, 228, 247, 255)
    for mask in range(16):
        ox, oy = (mask % 4) * TILE, (mask // 4) * TILE
        for y in range(TILE):
            for x in range(TILE):
                colour = wave if (y in (4, 10) and (x + y) % 6 < 3) else water
                if (not (mask & 1) and y < 2) or (not (mask & 4) and y >= TILE - 2) or \
                        (not (mask & 2) and x >= TILE - 2) or (not (mask & 8) and x < 2):
                    colour = foam
                o = ((oy + y) * image.width + (ox + x)) * 4
                image.pixels[o:o + 4] = bytes(colour)
    image.save(GAME / "assets" / path)

    tiles = [{"index": mask, "sourceX": (mask % 4) * TILE, "sourceY": (mask // 4) * TILE,
              "width": TILE, "height": TILE, "blocked": False, "flags": []} for mask in range(16)]
    write_json(GAME / "definitions" / "tilesets-water.json", {"tilesets": [{
        "id": str(uuid.uuid5(uuid.NAMESPACE_URL, "crybits/starter-game/tilesets/water")),
        "name": "tileset.water.name",
        "texture": asset_id(path),
        "tileWidth": TILE,
        "tileHeight": TILE,
        "tiles": tiles,
        "autotiles": [{"name": "water", "layout": "sixteen", "tiles": list(range(16))}],
    }]})
    return {"id": asset_id(path), "kind": "texture", "path": path}


# ---- Characters, monsters and icons -----------------------------------------------------------

# Our name: the pack's 4x4 (or 4x7) sheet. Its columns face down, up, left and right.
SHEETS = {
    "knight": "Actor/Character/Knight/SpriteSheet.png",
    "ninja": "Actor/Character/NinjaBlue/SpriteSheet.png",
    "hunter": "Actor/Character/Hunter/SpriteSheet.png",
    "shopkeeper": "Actor/Character/OldMan/SpriteSheet.png",
    "villager": "Actor/Character/Villager2/SpriteSheet.png",
    "woman": "Actor/Character/Woman/SpriteSheet.png",
    "slime": "Actor/Monster/Slime/Slime.png",
    "spider": "Actor/Monster/SpiderRed/SpriteSheet.png",
    "bat": "Actor/Monster/BlueBat/SpriteSheet.png",
    "mushroom": "Actor/Monster/Mushroom/mushroom.png",
    "skull": "Actor/Monster/Skull/SpriteSheet.png",
    "snake": "Actor/Monster/Snake/Snake.png",
}

# A strip of equal frames that faces one way: (file, frame width, stand, step, step).
BOSSES = {"cyclops": ("Actor/Boss/DemonCyclop/Walk.png", 50, 0, 1, 4)}

ICONS = {
    "gold": "Items/Object/MoneyBag.png",
    "health-potion": "Items/Potion/LifePot.png",
    "greater-health-potion": "Items/Potion/Medipack.png",
    "short-sword": "Items/WeaponCharacter/Sword/Sprite.png",
    "katana": "Items/WeaponCharacter/Katana/Sprite.png",
    "staff": "Items/WeaponCharacter/Stick/Sprite.png",
    "woodsman-axe": "Items/WeaponCharacter/Axe/Sprite.png",
    "lance": "Items/WeaponCharacter/Lance2/Sprite.png",
    "demon-blade": "Items/WeaponCharacter/BigSword/Sprite.png",
    "leather-armor": "Items/Equipment/Armor/ArmorCopper.png",
    "iron-armor": "Items/Equipment/Armor/ArmorIron.png",
    "iron-helmet": "Items/Equipment/Helmet/HelmetKnightIron.png",
    "iron-gauntlet": "Items/Equipment/Hand/GauntletKnightIron.png",
    "swift-boots": "Items/Equipment/Shoes/BootsLeather.png",
    "demon-eye": "Items/Equipment/Jewelry/PendantJewelGold.png",
    "spider-fang": "Items/Resource/feather.png",
    "slime-jelly": "Items/Resource/GemGreen.png",
    "bat-wing": "Items/Resource/GemPurple.png",
    "bone": "Items/WeaponCharacter/Bone/Sprite.png",
}

def character_sheet(path):
    """Engine layout: rows up, right, down, left; column 0 stands, columns 1 and 2 step."""
    source = Image.load(path)
    out = Image(3 * TILE, 4 * TILE)
    for row, column in enumerate((1, 3, 0, 2)):
        for step, frame in enumerate((0, 1, 3)):
            out.draw(source.crop(column * TILE, frame * TILE, TILE, TILE), step * TILE, row * TILE)
    return out


def character_animations():
    """Named clip indices in the 3x4 character layout (rows directions, columns frames)."""
    def frames(*columns):
        return [d * 3 + c for d in range(4) for c in columns]

    return {
        "directions": 4,
        "animations": [
            {"name": "idle", "frames": frames(0), "loop": True, "frameTicks": 10},
            {"name": "walk", "frames": frames(1, 2), "loop": True, "frameTicks": 6},
            {"name": "run", "frames": frames(1, 2), "loop": True, "frameTicks": 4},
            {"name": "attack", "frames": frames(0, 1, 2), "loop": False, "frameTicks": 4},
            {"name": "cast", "frames": frames(0, 2), "loop": False, "frameTicks": 6},
            {"name": "hurt", "frames": frames(1), "loop": False, "frameTicks": 8},
            {"name": "death", "frames": frames(2), "loop": False, "frameTicks": 30},
        ],
    }


def boss_sheet(path, width, *frames):
    source = Image.load(path)
    out = Image(3 * width, 4 * source.height)
    for row in range(4):
        for step, frame in enumerate(frames):
            out.draw(source.crop(frame * width, 0, width, source.height), step * width, row * source.height)
    return out


def icon(path):
    """The drawn part of the picture, centred on one 16 px cell."""
    source = Image.load(path)
    x, y, width, height = source.bounds()
    width, height, x, y = min(width, TILE), min(height, TILE), x + max(0, width - TILE) // 2, y + max(0, height - TILE) // 2
    out = Image(TILE, TILE)
    out.draw(source.crop(x, y, width, height), (TILE - width) // 2, (TILE - height) // 2)
    return out


# ---- Sound ------------------------------------------------------------------------------------

SOUNDS = {
    "click": "Audio/Sounds/Menu/Accept.wav",
    "swing": "Audio/Sounds/Whoosh & Slash/Slash.wav",
    "hit": "Audio/Sounds/Hit & Impact/Hit1.wav",
    "hurt": "Audio/Sounds/Hit & Impact/Impact.wav",
    "kill": "Audio/Sounds/Hit & Impact/Hit5.wav",
    "pickup": "Audio/Sounds/Bonus/Bonus.wav",
    "coin": "Audio/Sounds/Bonus/Coin.wav",
    "levelup": "Audio/Jingles/LevelUp1.wav",
    "death": "Audio/Jingles/GameOver.wav",
}
MUSIC = ("Audio/Musics/4 - Village.ogg", 40)


def build_audio(pack):
    out = GAME / "audio"
    out.mkdir(exist_ok=True)
    ffmpeg = ["ffmpeg", "-v", "error", "-y", "-nostdin"]
    tail = ["-ac", "1", "-ar", "22050", "-map_metadata", "-1", "-fflags", "+bitexact"]
    for name, relative in SOUNDS.items():
        subprocess.run([*ffmpeg, "-i", str(pack / relative), *tail, "-c:a", "pcm_s16le", str(out / f"{name}.wav")], check=True)
    # ADPCM keeps the loop a quarter of the size of plain PCM.
    music, seconds = MUSIC
    subprocess.run([*ffmpeg, "-t", str(seconds), "-i", str(pack / music), *tail, "-c:a", "adpcm_ms",
                    str(out / "music.wav")], check=True)


# ---- Manifest ---------------------------------------------------------------------------------

def asset_id(path):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, "crybits/starter-game/" + path))


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    pack = Path(sys.argv[1]).resolve()
    shutil.rmtree(GAME / "assets", ignore_errors=True)
    shutil.copyfile(pack / "LICENSE.txt", GAME / "LICENSE-NinjaAdventure.txt")

    build_tilesets(pack)
    assets = [{"id": asset_id(f"textures/tiles-{key}.png"), "kind": "texture", "path": f"textures/tiles-{key}.png"}
              for key in TILESETS]
    assets.append(build_water_tileset())

    for name, relative in ICONS.items():
        icon(pack / relative).save(GAME / "assets" / "icons" / f"{name}.png")
        assets.append({"id": asset_id(f"icons/{name}.png"), "kind": "texture", "path": f"icons/{name}.png"})

    def sheet(name, image):
        path = f"sprites/{name}.png"
        image.save(GAME / "assets" / path)
        width, height = image.width // 3, image.height // 4
        # The position of a body is its middle; the feet sit a little below it.
        assets.append({
            "id": asset_id(path), "kind": "spriteSheet", "path": path,
            "pivotX": width // 2, "pivotY": height * 5 // 8 if width == TILE else height * 2 // 3,
            "frames": [{"x": c * width, "y": r * height, "width": width, "height": height, "durationTicks": 6}
                       for r in range(4) for c in range(3)],
            "sheet": character_animations()})

    for name, relative in SHEETS.items():
        sheet(name, character_sheet(pack / relative))
    for name, (relative, width, *frames) in BOSSES.items():
        sheet(name, boss_sheet(pack / relative, width, *frames))

    write_json(GAME / "assets.json", {"assets": assets})
    build_audio(pack)


if __name__ == "__main__":
    main()
