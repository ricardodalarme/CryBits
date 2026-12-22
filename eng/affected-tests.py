#!/usr/bin/env python3
"""Print the test projects a change can affect. Usage: affected-tests.py <base-ref>

A test project is affected when it, or any project it references, has a changed file.
Changes to the shared build settings affect every test project.
"""
import os, pathlib, re, subprocess, sys

root = pathlib.Path(__file__).resolve().parent.parent
base = sys.argv[1]
changed = subprocess.run(["git", "-C", str(root), "diff", "--name-only", f"{base}...HEAD"],
                         check=True, capture_output=True, text=True).stdout.split()

projects = {}
for top in ("src", "tests", "tools", "prototypes"):
    for file in (root / top).rglob("*.csproj"):
        if "legacy" in file.parts:
            continue
        references = re.findall(r'<ProjectReference\s+Include="([^"]+)"', file.read_text(encoding="utf-8-sig"))
        projects[file.resolve()] = {(file.parent / r.replace("\\", "/")).resolve() for r in references}

tests = sorted(p for p in projects if p.parent.parent == root / "tests")
everything = any(re.match(r"(Directory\.[^/]+|global\.json|eng/.*\.props)$", c) for c in changed)

dirty = set()
for path in changed:
    if path.startswith("protocol/"):
        path = "src/CryBits.Protocol/schema"
    elif path.startswith("samples/"):
        dirty.update(p for p in projects if p.stem in ("CryBits.Editors.Tests", "CryBits.Client.Host.Tests"))
        path = "tests/CryBits.Content.Tests/samples"
    parent = (root / path).parent
    while parent != root:
        owned = [p for p in projects if p.parent == parent]
        if owned:
            dirty.update(owned)
            break
        parent = parent.parent

def reaches(project, seen):
    if project in dirty:
        return True
    seen.add(project)
    return any(r in projects and r not in seen and reaches(r, seen) for r in projects[project])

# The architecture tests read the whole repository.
for test in tests:
    if everything or test.stem == "CryBits.Tests.Architecture" or reaches(test, set()):
        print(test.relative_to(root).as_posix())
