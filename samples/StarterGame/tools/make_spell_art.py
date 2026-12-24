#!/usr/bin/env python3
"""Draws the spell icons and the firebolt of the sample, and lists them in assets.json. No outside art."""
import json, pathlib, struct, uuid, zlib

GAME = pathlib.Path(__file__).resolve().parent.parent
CLEAR = (0, 0, 0, 0)


def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


def save(name, pixel):
    rows = bytearray()
    for y in range(16):
        rows.append(0)
        for x in range(16):
            rows += bytes(pixel(x - 7.5, y - 7.5))
    header = struct.pack(">IIBBBBB", 16, 16, 8, 6, 0, 0, 0)
    (GAME / "assets" / "icons" / f"{name}.png").write_bytes(
        b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b""))


def flame(x, y):
    d = x * x + (y - 2) ** 2 * (1.0 if y > 2 else 0.35)
    if d < 9:
        return (255, 235, 130, 255)
    if d < 22:
        return (250, 140, 40, 255)
    return (190, 50, 30, 255) if d < 33 else CLEAR


def cross(x, y):
    inside = (abs(x) < 2.6 and abs(y) < 6.6) or (abs(y) < 2.6 and abs(x) < 6.6)
    if not inside:
        return CLEAR
    return (200, 255, 210, 255) if abs(x) < 1.6 and abs(y) < 1.6 else (70, 200, 100, 255)


def chevrons(x, y):
    for offset in (-4, 2):
        if abs(x - offset - (4 - abs(y))) < 1.6 and abs(y) < 6:
            return (130, 220, 255, 255)
    return CLEAR


def ring(x, y):
    d = x * x + y * y
    if 20 < d < 48 and not (x > 0 and abs(y) < 2):
        return (215, 220, 230, 255) if d < 34 else (130, 140, 160, 255)
    return CLEAR


def book(x, y):
    if abs(x) > 5.6 or abs(y) > 6.6:
        return CLEAR
    if x > 3.6:
        return (235, 225, 195, 255)
    if abs(x) < 1.6 and abs(y) < 1.6:
        return (250, 205, 80, 255)
    return (120, 60, 140, 255)


def bolt(x, y):
    d = x * x + y * y
    if d < 8:
        return (255, 240, 170, 255)
    if d < 22:
        return (250, 140, 40, 255)
    return (200, 60, 30, 190) if d < 34 else CLEAR


ART = {"spell-firebolt": flame, "spell-mend": cross, "spell-dash": chevrons,
       "spell-whirlwind": ring, "spell-tome": book, "firebolt": bolt}


def main():
    manifest = GAME / "assets.json"
    content = json.loads(manifest.read_text(encoding="utf-8"))
    known = {asset["path"] for asset in content["assets"]}
    for name, pixel in ART.items():
        save(name, pixel)
        path = f"icons/{name}.png"
        if path not in known:
            identity = str(uuid.uuid5(uuid.NAMESPACE_URL, "crybits/starter-game/" + path))
            content["assets"].append({"id": identity, "kind": "texture", "path": path})
    for name in ("spell-fire", "spell-holy", "spell-wind"):
        path = f"audio/{name}.wav"
        if path not in known:
            identity = str(uuid.uuid5(uuid.NAMESPACE_URL, "crybits/starter-game/" + path))
            content["assets"].append({"id": identity, "kind": "sound", "path": path})
    manifest.write_text(json.dumps(content, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
