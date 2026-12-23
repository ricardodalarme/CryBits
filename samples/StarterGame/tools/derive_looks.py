#!/usr/bin/env python3
"""Builds the layered-look overlay sheets from the demo's existing Ninja Adventure sprites.

    python3 -I samples/StarterGame/tools/derive_looks.py

The engine's looks compose several sprite sheets that share one frame layout. This script derives
those overlay sheets from art the demo already ships, so the sample needs no new source artwork:

- hair/head overlays extracted from the character sheets' head rows;
- armor overlays extracted from the torso rows;
- weapon overlays built from the existing weapon icons.

It also adds or refreshes the matching entries in assets.json. Every output is deterministic.
"""
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
GAME = HERE.parent
sys.path.insert(0, str(HERE))

import convert_assets as ca

TILE = 16

# Stable asset identities for the derived sheets.
LOOK_ASSETS = {
    "look-hair-knight": ("a1000000-0000-4000-8000-000000000001", "sprites/look-hair-knight.png"),
    "look-hair-ninja": ("a1000000-0000-4000-8000-000000000002", "sprites/look-hair-ninja.png"),
    "look-hair-hunter": ("a1000000-0000-4000-8000-000000000003", "sprites/look-hair-hunter.png"),
    "look-weapon-sword": ("a1000000-0000-4000-8000-000000000004", "sprites/look-weapon-sword.png"),
    "look-weapon-katana": ("a1000000-0000-4000-8000-000000000005", "sprites/look-weapon-katana.png"),
    "look-armor": ("a1000000-0000-4000-8000-000000000006", "sprites/look-armor.png"),
    "look-helmet": ("a1000000-0000-4000-8000-000000000007", "sprites/look-helmet.png"),
}

# Hair colours per source sheet (the head outline is added around them).
HAIR_COLOURS = {
    "knight": {(141, 151, 127), (227, 241, 245)},
    "ninja": {(242, 234, 241)},
    "hunter": {(209, 75, 52), (143, 62, 86)},
}
OUTLINE = (20, 27, 27)


def frame_at(image, x0, y0):
    return image.crop(x0, y0, TILE, TILE)


def pixel(image, x, y):
    index = (y * image.width + x) * 4
    return tuple(image.pixels[index:index + 4])


def set_pixel(image, x, y, rgba):
    index = (y * image.width + x) * 4
    image.pixels[index:index + 4] = bytes(rgba)


def extract_hair(source, colours):
    """Keeps the head-row pixels whose colour is a hair colour, plus their outline."""
    out = ca.Image(source.width, source.height)
    for y0 in range(0, source.height, TILE):
        for x0 in range(0, source.width, TILE):
            keep = [[False] * TILE for _ in range(TILE)]
            for y in range(1, 9):
                for x in range(TILE):
                    r, g, b, a = pixel(source, x0 + x, y0 + y)
                    if a and (r, g, b) in colours:
                        keep[y][x] = True
            for y in range(1, 9):
                for x in range(TILE):
                    if keep[y][x]:
                        set_pixel(out, x0 + x, y0 + y, pixel(source, x0 + x, y0 + y))
            for y in range(1, 9):
                for x in range(TILE):
                    if keep[y][x]:
                        continue
                    if any(
                        0 <= y + dy < TILE and 0 <= x + dx < TILE and keep[y + dy][x + dx]
                        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1))
                    ):
                        r, g, b, a = pixel(source, x0 + x, y0 + y)
                        if a and (r, g, b) == OUTLINE:
                            set_pixel(out, x0 + x, y0 + y, (r, g, b, a))
    return out


def extract_rows(source, first_row, last_row):
    out = ca.Image(source.width, source.height)
    for y0 in range(0, source.height, TILE):
        for x0 in range(0, source.width, TILE):
            for y in range(first_row, last_row):
                for x in range(TILE):
                    rgba = pixel(source, x0 + x, y0 + y)
                    if rgba[3]:
                        set_pixel(out, x0 + x, y0 + y, rgba)
    return out


def build_weapon(icon_path):
    icon = ca.Image.load(icon_path)
    bx, by, bw, bh = icon.bounds()
    part = icon.crop(bx, by, bw, bh)
    out = ca.Image(3 * TILE, 4 * TILE)
    offsets = [(2, 0), (10, 0), (10, 0), (0, 0)]
    for row, (ox, oy) in enumerate(offsets):
        for step in range(3):
            out.draw(part, (step * TILE) + ox, (row * TILE) + oy)
    return out


def main():
    sprites = GAME / "assets" / "sprites"
    icons = GAME / "assets" / "icons"

    knight = ca.Image.load(sprites / "knight.png")
    ninja = ca.Image.load(sprites / "ninja.png")
    hunter = ca.Image.load(sprites / "hunter.png")

    outputs = {
        "look-hair-knight": extract_hair(knight, HAIR_COLOURS["knight"]),
        "look-hair-ninja": extract_hair(ninja, HAIR_COLOURS["ninja"]),
        "look-hair-hunter": extract_hair(hunter, HAIR_COLOURS["hunter"]),
        "look-weapon-sword": build_weapon(icons / "short-sword.png"),
        "look-weapon-katana": build_weapon(icons / "katana.png"),
        "look-armor": extract_rows(hunter, 8, 16),
        "look-helmet": extract_rows(knight, 1, 9),
    }

    manifest_path = GAME / "assets.json"
    manifest = json.loads(manifest_path.read_text())
    template = next(
        asset for asset in manifest["assets"]
        if asset["id"] == "e389ad38-38f3-5197-9896-185e9a7e2175"
    )

    for name, image in outputs.items():
        asset_id, relative = LOOK_ASSETS[name]
        image.save(GAME / "assets" / relative)
        entry = {
            "id": asset_id,
            "kind": "spriteSheet",
            "path": relative,
            "pivotX": template["pivotX"],
            "pivotY": template["pivotY"],
            "frames": template["frames"],
            "sheet": template["sheet"],
        }
        existing = next((asset for asset in manifest["assets"] if asset["id"] == asset_id), None)
        if existing is None:
            manifest["assets"].append(entry)
        else:
            existing.clear()
            existing.update(entry)

    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n")


if __name__ == "__main__":
    main()
