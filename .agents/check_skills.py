#!/usr/bin/env python3
"""Checks every skill: header, size, links, and that AGENTS.md lists it. No packages needed."""
import re
import sys
from pathlib import Path

AGENTS = Path(__file__).resolve().parent
ROOT = AGENTS.parent
# Limits from the Agent Skills format.
MAX_NAME, MAX_DESCRIPTION, MAX_LINES = 64, 1024, 500

problems = []


def check_links(path: Path) -> None:
    text = re.sub(r"```.*?```", "", path.read_text(encoding="utf-8"), flags=re.S)
    for target in re.findall(r"\]\(([^)#]+)[^)]*\)", text):
        if "://" not in target and not (path.parent / target).exists():
            problems.append(f"{path.relative_to(ROOT)}: broken link {target}")


contract = (ROOT / "AGENTS.md").read_text(encoding="utf-8")
folders = sorted(p for p in (AGENTS / "skills").iterdir() if p.is_dir())
for folder in folders:
    skill = folder / "SKILL.md"
    where = f".agents/skills/{folder.name}"
    if not skill.exists():
        problems.append(f"{where}: SKILL.md is missing")
        continue
    text = skill.read_text(encoding="utf-8")
    header = re.match(r"---\nname: (.+)\ndescription: (.+)\n---\n", text)
    if not header:
        problems.append(f"{where}: header must be exactly name and description, one line each")
        continue
    name, description = header.groups()
    if name != folder.name or not re.fullmatch(r"[a-z0-9-]+", name) or len(name) > MAX_NAME:
        problems.append(f"{where}: bad name {name!r}; it must match the folder")
    if len(description) > MAX_DESCRIPTION or "Use when" not in description or ": " in description:
        problems.append(f"{where}: description needs 'Use when', no colon, at most {MAX_DESCRIPTION} characters")
    if len(text.splitlines()) > MAX_LINES:
        problems.append(f"{where}: longer than {MAX_LINES} lines; move details to references/")
    if f"`{name}`" not in contract:
        problems.append(f"AGENTS.md does not list `{name}`")
    for reference in folder.rglob("*"):
        if reference.is_file() and reference != skill and str(reference.relative_to(folder)) not in text:
            problems.append(f"{where}: SKILL.md never mentions {reference.relative_to(folder)}")
    for page in folder.rglob("*.md"):
        check_links(page)
check_links(ROOT / "AGENTS.md")
check_links(AGENTS / "README.md")

print("\n".join(problems) or f"ok: {len(folders)} skills")
sys.exit(bool(problems))
