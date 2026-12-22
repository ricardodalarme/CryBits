#!/usr/bin/env python3
"""Print the test projects a change can affect. Usage: affected-tests.py <base-ref>

Projects come from CryBits.slnx, so moving or renaming one needs no change here. A project is
dirty when a changed file is in its folder or matches an item it includes from outside it.
A changed file that no project owns dirties the tests whose sources name its top folder.
A test project is affected when it, or any project it references, is dirty. A test project
with no references checks the repository itself and always runs. Changes to the shared build
settings affect every test project.
"""
import fnmatch, os, pathlib, re, subprocess, sys
import xml.etree.ElementTree as xml

root = pathlib.Path(__file__).resolve().parent.parent
base = sys.argv[1]
changed = subprocess.run(["git", "-C", str(root), "diff", "--name-only", "--no-renames", f"{base}...HEAD"],
                         check=True, capture_output=True, text=True).stdout.splitlines()


def resolve(folder, include):
    return pathlib.Path(os.path.normpath(folder / include.replace("\\", "/")))


references, outside, tests = {}, {}, []
for entry in xml.parse(root / "CryBits.slnx").iter("Project"):
    project = root / entry.get("Path")
    document = xml.parse(project)
    references[project] = {resolve(project.parent, r.get("Include")) for r in document.iter("ProjectReference")}
    outside[project] = [
        resolve(project.parent, include).as_posix().replace("**/", "*")
        for item in document.iter() if item.tag != "ProjectReference"
        for include in item.get("Include", "").split(";") if include.startswith("..")
    ]
    if any(p.get("Include", "").startswith("xunit") for p in document.iter("PackageReference")):
        tests.append(project)


def sources_name(project, folder):
    pattern = re.compile(rf'"{re.escape(folder)}["/]')
    return any(pattern.search(source.read_text(encoding="utf-8-sig"))
               for source in project.parent.rglob("*.cs"))


dirty = set()
for name in changed:
    path = root / name
    inside = {p for p in references if path.is_relative_to(p.parent)}
    dirty.update(inside)
    if inside:
        continue
    # fnmatch's * crosses folders, so it stands in for MSBuild's **.
    dirty.update(p for p in references
                 if any(fnmatch.fnmatch(path.as_posix(), pattern) for pattern in outside[p]))
    if "/" in name:
        dirty.update(t for t in tests if sources_name(t, name.split("/")[0]))


def reaches(project, seen):
    if project in dirty:
        return True
    seen.add(project)
    return any(r in references and r not in seen and reaches(r, seen) for r in references[project])


everything = any(re.match(r"(Directory\.[^/]+|global\.json)$", c) for c in changed)

for test in sorted(tests):
    if everything or not references[test] or reaches(test, set()):
        print(test.relative_to(root).as_posix())
