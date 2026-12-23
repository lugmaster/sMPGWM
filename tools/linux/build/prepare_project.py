"""Resolve startup resources in a staged Godot project before its UID cache exists."""
from pathlib import Path
import re
import sys


def prepare_project(project):
    settings = project / "project.godot"
    text = settings.read_text(encoding="utf-8")
    for key, pattern in (("run/main_scene", "*.tscn"), ("buses/default_bus_layout", "*.tres")):
        match = re.search(rf'^{key}="(uid://[^"]+)"', text, re.MULTILINE)
        if not match:
            continue
        uid = match.group(1)
        for resource in project.rglob(pattern):
            with resource.open("rb") as file:
                if f'uid="{uid}"'.encode() not in file.readline():
                    continue
            path = resource.relative_to(project).as_posix()
            text = text[:match.start(1)] + "res://" + path + text[match.end(1):]
            break
        else:
            raise ValueError(f"Cannot resolve {key} ({uid}) in {project}")
    settings.write_text(text, encoding="utf-8", newline="\n")


if __name__ == "__main__":
    prepare_project(Path(sys.argv[1]))
