"""Bundle only the pinned collection's PixelPlanets runtime dependencies."""
import json
from pathlib import Path
import re


def main():
    root = Path(__file__).resolve().parent
    settings = json.loads((root / 'rendering.json').read_text())
    source = Path(settings['source_project'])
    revision = json.loads((root / 'orb_collections/0003e5cdfffa464595036ca94d2ef995/preset.json').read_text())['current_revision']
    collection = json.loads((root / 'orb_collections/0003e5cdfffa464595036ca94d2ef995/revisions' / (revision + '.json')).read_text())['content']
    target = root.parents[1] / 'sMPGWM.Game/assets/world/celestial/PixelPlanets'
    pending = [orb['construction']['scene'][6:] for orb in collection['orb_presets']]
    seen = set()
    while pending:
        relative = pending.pop()
        if relative.startswith("Planets/Star/"):
            continue
        if relative in seen:
            continue
        if not relative.startswith('Planets/') or '..' in relative:
            raise ValueError('Invalid dependency: ' + relative)
        seen.add(relative)
        content = (source / relative).read_text(encoding='utf-8')
        pending.extend(re.findall(r'res://(Planets/[^"\s]+)', content))
        content = content.replace('res://Planets/', 'res://assets/world/celestial/PixelPlanets/Planets/')
        content = re.sub(r' uid="uid://[^"]+"', '', content)
        if relative.endswith('.gdshader') and 'light_origin' in content:
            content = content.replace('shader_type canvas_item;', 'shader_type canvas_item;\nuniform bool smpgwm_full_light = false;', 1)
            content = re.sub(r'float (d_light|light_d)\s*=\s*([^;]+);', r'float \1 = smpgwm_full_light ? 0.0 : (\2);', content)
        if relative.endswith('.gd'):
            if relative == 'Planets/Planet.gd':
                content = content.replace('var time =', 'var surface_rng = RandomNumberGenerator.new()\n\nvar time =', 1)
            content = content.replace('func set_seed(sd):', 'func set_seed(sd):\n\tsurface_rng.seed = sd')
            start = content.find('func set_seed(sd):')
            if start >= 0:
                end = content.find('\nfunc ', start + 1)
                if end < 0:
                    end = len(content)
                content = content[:start] + content[start:end].replace('randf_range(', 'surface_rng.randf_range(') + content[end:]
        output = target / relative
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_text(content, encoding='utf-8', newline='\n')
    (target / 'LICENSE.PixelPlanets').write_bytes((source / 'LICENSE').read_bytes())
    print(f'Bundled {len(seen)} runtime source files and PixelPlanets license.')


if __name__ == '__main__':
    main()
