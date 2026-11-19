"""Refresh the local icon browser from the C# references and existing PNG atlases.

Uses Python's standard library only. The supported C# layouts are the explicit
CreateIcon list emitted by Generate-IconAtlases.ps1 and the integer grid emitted
by build_icons_two.py. Unexpected layouts fail instead of producing a partial
catalog.
"""

import ast
import json
import operator
from pathlib import Path
import re
import struct


ROOT = Path(__file__).resolve().parents[2]
GAME = ROOT / "sMPGWM.Game"
UI = GAME / "Scripts/UtilitySystem/UiComponents"
OUTPUT = Path(__file__).with_name("catalog.js")
OPERATORS = {
    ast.Add: operator.add,
    ast.Sub: operator.sub,
    ast.Mult: operator.mul,
    ast.FloorDiv: operator.floordiv,
    ast.Mod: operator.mod,
}


def integer_expression(expression, index):
    """Evaluate the limited integer arithmetic used in generated atlas grids."""
    tree = ast.parse(expression.replace("/", "//"), mode="eval")

    def evaluate(node):
        if isinstance(node, ast.Constant) and type(node.value) is int:
            return node.value
        if isinstance(node, ast.Name) and node.id == "index":
            return index
        if isinstance(node, ast.BinOp) and type(node.op) in OPERATORS:
            left, right = evaluate(node.left), evaluate(node.right)
            if left < 0 or right < 0:
                raise ValueError("Atlas expressions must use nonnegative values")
            return OPERATORS[type(node.op)](left, right)
        raise ValueError(f"Unsupported atlas expression: {expression}")

    return evaluate(tree.body)


def png_size(path):
    with path.open("rb") as stream:
        header = stream.read(24)
    if len(header) != 24 or header[:8] != b"\x89PNG\r\n\x1a\n" or header[12:16] != b"IHDR":
        raise ValueError(f"Not a PNG atlas: {path}")
    return struct.unpack(">II", header[16:24])


def parse_icons(path):
    text = path.read_text(encoding="utf-8-sig")
    set_name = path.stem
    load = re.search(
        r"internal static IconDefinition\[\] LoadDefinitions.*?(?=public static class|\Z)",
        text,
        re.S,
    )
    if not load:
        raise ValueError(f"Missing LoadDefinitions in {path}")
    load_text = load.group()
    provider = re.search(r"new IconAtlasProvider\((.*?)\);", load_text, re.S)
    if not provider:
        raise ValueError(f"Missing atlas provider in {path}")
    atlas_paths = re.findall(r'"(res://[^"\r\n]+\.png)"', provider.group(1))
    if not atlas_paths:
        raise ValueError(f"Missing PNG atlas paths in {path}")
    atlases = []
    for resource in atlas_paths:
        relative = Path(resource.removeprefix("res://"))
        atlas_path = (GAME / relative).resolve()
        if not atlas_path.is_relative_to(GAME.resolve()):
            raise ValueError(f"Atlas outside the game directory: {resource}")
        atlases.append(("../../sMPGWM.Game/" + relative.as_posix(), png_size(atlas_path)))

    calls = re.findall(r"atlasProvider\.CreateIcon\(([^()]*)\)", load_text)
    if len(calls) != load_text.count("atlasProvider.CreateIcon("):
        raise ValueError(f"Unsupported CreateIcon expression in {path}")
    grid_count = re.search(r"var icons = new IconDefinition\[(\d+)\];", load_text)
    if grid_count:
        expected_loop = re.search(
            r"for\s*\(var index = 0; index < icons\.Length; index\+\+\)\s*"
            r"icons\[index\] = atlasProvider\.CreateIcon\(", load_text
        )
        if len(calls) != 1 or not expected_loop:
            raise ValueError(f"Unsupported atlas grid loop in {path}")
        definitions = [calls[0]] * int(grid_count.group(1))
    else:
        definitions = calls
    if not definitions:
        raise ValueError(f"No icon definitions in {path}")

    regions = []
    for index, arguments in enumerate(definitions):
        values = [integer_expression(argument.strip(), index) for argument in arguments.split(",")]
        if len(values) != 5:
            raise ValueError(f"Expected five CreateIcon arguments in {path}")
        atlas, x, y, width, height = values
        if not 0 <= atlas < len(atlases):
            raise ValueError(f"Unknown atlas {atlas} for {set_name} index {index}")
        src, (atlas_width, atlas_height) = atlases[atlas]
        if min(x, y) < 0 or min(width, height) <= 0 or x + width > atlas_width or y + height > atlas_height:
            raise ValueError(f"Out-of-bounds region for {set_name} index {index}: {values}")
        regions.append((src, [x, y, width, height]))

    token_pattern = (
        r"public static class (?P<group>\w+)|"
        r"public static IconDefinition (?P<name>\w+)\s*=>\s*"
        r"IconDefinitions\.(?P<getter>GetIcon(?:Two)?)\((?P<index>\d+)\);"
    )
    group = None
    references = set()
    indices = set()
    icons = []
    expected_getter = "GetIconTwo" if set_name == "IconsTwo" else "GetIcon"
    for token in re.finditer(token_pattern, text):
        if token.group("group"):
            group = token.group("group")
            continue
        name = token.group("name")
        index = int(token.group("index"))
        if group in (None, set_name) or token.group("getter") != expected_getter:
            raise ValueError(f"Unexpected reference for {set_name}.{name}")
        reference = f"{set_name}.{group}.{name}"
        if reference in references or index in indices or not 0 <= index < len(regions):
            raise ValueError(f"Duplicate or invalid reference: {reference}, index {index}")
        references.add(reference)
        indices.add(index)
        src, rect = regions[index]
        icons.append({
            "id": reference,
            "kind": "icon",
            "set": set_name,
            "group": group,
            "name": name,
            "reference": reference,
            "index": index,
            "src": src,
            "rect": rect,
        })
    property_count = len(re.findall(r"public static IconDefinition \w+\s*=>", text))
    if len(icons) != property_count or indices != set(range(len(regions))):
        raise ValueError(f"Incomplete icon catalog for {set_name}: {len(icons)} references, {len(regions)} regions")
    return icons


def build_catalog():
    icons = []
    for name in ("IconsOne", "IconsTwo"):
        entries = parse_icons(UI / f"{name}.cs")
        icons.extend(entries)
        print(f"{name}: {len(entries):,} icons")
    return {"icons": icons}


def main():
    catalog = build_catalog()
    payload = json.dumps(catalog, ensure_ascii=True, separators=(",", ":"))
    OUTPUT.write_text(
        "// Generated by build_catalog.py. Refresh after changing icon definitions.\n"
        + "window.ASSET_CATALOG = " + payload + ";\n",
        encoding="utf-8",
    )
    print(f"Wrote {OUTPUT}")


if __name__ == "__main__":
    main()
