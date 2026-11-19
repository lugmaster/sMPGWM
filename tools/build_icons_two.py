"""Build the development icon atlas. Requires Pillow; pass the source directory."""
import math
import re
import sys
from pathlib import Path

from PIL import Image, ImageOps

root = Path(__file__).resolve().parents[1]
source = Path(sys.argv[1]).resolve()
ui = root / 'sMPGWM.Game/Scripts/UtilitySystem/UiComponents'
size = max(map(int, re.findall(r'IconSize\.\w+ => (\d+)', (ui / 'IconSizeExtensions.cs').read_text())))
files = sorted(source.rglob('*.png'), key=lambda p: p.relative_to(source).as_posix())
if not files:
    raise SystemExit('No PNGs found')
stride = size + 4
columns = math.ceil(math.sqrt(len(files)))
atlas = Image.new('RGBA', (columns * stride, math.ceil(len(files) / columns) * stride))

def identifier(value):
    name = ''.join(part[0].upper() + part[1:] for part in re.findall(r'[A-Za-z0-9]+', value))
    return name if name and not name[0].isdigit() else 'Icon' + name

groups = {}
keys = set()
for index, path in enumerate(files):
    group = identifier('_'.join(path.relative_to(source).parts[:-1]) or 'General')
    name = identifier(path.stem)
    if name == group:
        name += 'Icon'
    if (group, name) in keys:
        raise ValueError(f'Duplicate C# identifier: {group}.{name}')
    keys.add((group, name))
    groups.setdefault(group, []).append((name, index))
    with Image.open(path) as original:
        icon = ImageOps.contain(original.convert('RGBA'), (size, size), Image.Resampling.LANCZOS)
    x, y = index % columns * stride + 2, index // columns * stride + 2
    atlas.paste(icon, (x + (size - icon.width) // 2, y + (size - icon.height) // 2))

header = (ui / 'IconsOne.cs').read_text().split('    internal static IconDefinition[] LoadDefinitions')[0]
header = header.replace('class IconsOne', 'class IconsTwo').replace('typeof(IconsOne)', 'typeof(IconsTwo)')
lines = [header, '    internal static IconDefinition[] LoadDefinitions(out IconAtlasProvider atlasProvider)', '    {',
         '        atlasProvider = new IconAtlasProvider("res://assets/ui/icons/atlases/icons_2.png");',
         f'        var icons = new IconDefinition[{len(files)}];',
         '        for (var index = 0; index < icons.Length; index++)',
         f'            icons[index] = atlasProvider.CreateIcon(0, index % {columns} * {stride} + 2, index / {columns} * {stride} + 2, {size}, {size});',
         '        return icons;', '    }']
for group, entries in groups.items():
    lines.extend(['', f'    public static class {group}', '    {'])
    for name, index in entries:
        lines.append(f'        public static IconDefinition {name} => IconDefinitions.GetIconTwo({index});')
    lines.append('    }')
lines.append('}')
destination = root / 'sMPGWM.Game/assets/ui/icons/atlases/icons_2.png'
atlas.save(destination)
(ui / 'IconsTwo.cs').write_text('\n'.join(lines) + '\n', encoding='utf-8')
with Image.open(destination) as saved:
    assert saved.size == atlas.size and saved.mode == 'RGBA'
assert len(keys) == len(files)
print(f'{len(files)} icons, {size}px cells, {atlas.width}x{atlas.height} atlas: {destination}')
