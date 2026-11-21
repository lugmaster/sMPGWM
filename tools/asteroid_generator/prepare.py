from pathlib import Path
import bpy

root = Path(__file__).resolve().parent
text = bpy.data.texts.get('asteroid_generator.py')
if text:
    bpy.data.texts.remove(text)
text = bpy.data.texts.load(str(root / 'asteroid_generator.py'))
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type == 'TEXT_EDITOR':
            area.spaces.active.text = text
bpy.ops.wm.save_as_mainfile(filepath=str(root / 'asteroid_workshop.blend'))
