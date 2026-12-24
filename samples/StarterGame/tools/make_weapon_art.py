#!/usr/bin/env python3
"""Draws the dagger and bow icons and writes the weapon sounds of the sample, and lists them in assets.json. No outside art."""
import json, math, random, struct, uuid, wave

from make_spell_art import CLEAR, GAME, save

RATE = 22050
STEEL = (215, 220, 230, 255)
WOOD = (150, 95, 45, 255)


def save_wav(name, samples):
    with wave.open(str(GAME / "assets" / "audio" / name), "wb") as wav:
        wav.setnchannels(1)
        wav.setsampwidth(2)
        wav.setframerate(RATE)
        wav.writeframes(b"".join(struct.pack("<h", int(max(-0.95, min(0.95, s)) * 32767)) for s in samples))


def dagger(x, y):
    along, across = (x - y) / 1.414, (x + y) / 1.414
    if -1 < along < 8 and abs(across) < 1.4 - max(0, along - 5) * 0.4:
        return STEEL
    if -2.6 < along <= -1 and abs(across) < 3:
        return (250, 205, 80, 255)
    return WOOD if -7 < along <= -2.6 and abs(across) < 1.1 else CLEAR


def bow(x, y):
    along, across = (x - y) / 1.414, (x + y) / 1.414
    if abs(along) < 0.6 and abs(across) < 8:
        return (235, 235, 235, 255)
    curve = 4.6 * (1 - (across / 8.5) ** 2)
    return WOOD if abs(across) < 8.5 and abs(along - curve) < 1.2 else CLEAR


def noise(seconds, start, end, volume):
    """Filtered noise whose brightness slides from start to end, with a short attack and a tail."""
    draw, out, low = random.Random(7), [], 0.0
    count = int(RATE * seconds)
    for index in range(count):
        part = index / count
        low += (start + (end - start) * part) * (draw.uniform(-1, 1) - low)
        out.append(low * volume * min(1.0, part * 12) * (1 - part) ** 1.5)
    return out


def twang(seconds):
    return [0.5 * math.sin(2 * math.pi * 180 * (i / RATE) * (1 + 0.04 * math.sin(i / 90)))
            * math.exp(-i / (RATE * seconds / 4)) for i in range(int(RATE * seconds))]


SOUNDS = {
    "swing-dagger": noise(0.09, 0.5, 0.8, 0.8),
    "swing-spear": noise(0.16, 0.15, 0.7, 0.9),
    "swing-axe": noise(0.34, 0.2, 0.04, 2.2),
    "bow-shot": twang(0.25),
}


def main():
    save("dagger", dagger)
    save("bow", bow)
    for name, samples in SOUNDS.items():
        save_wav(f"{name}.wav", samples)
    manifest = GAME / "assets.json"
    content = json.loads(manifest.read_text(encoding="utf-8"))
    known = {asset["path"] for asset in content["assets"]}
    listed = [("texture", "icons/dagger.png"), ("texture", "icons/bow.png")]
    listed += [("sound", f"audio/{name}.wav") for name in SOUNDS]
    for kind, path in listed:
        identity = str(uuid.uuid5(uuid.NAMESPACE_URL, "crybits/starter-game/" + path))
        if path not in known:
            content["assets"].append({"id": identity, "kind": kind, "path": path})
        print(path, identity)
    manifest.write_text(json.dumps(content, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
