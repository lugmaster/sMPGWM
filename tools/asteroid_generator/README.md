# Asteroid authoring in Blender

Double-click `open_blender.cmd` to open `asteroid_workshop.blend` in Blender 5.3.
Select the **Scripting** workspace and the `asteroid_generator.py` text in the
Text Editor. Adjust its configuration, then press **Alt+P** with the mouse over
the Text Editor (or click Run Script).

Generation settings have been restored to the upstream defaults: eight asteroids,
64 animation frames each, `RESOLUTION_MAX = 512`, `SCALE_TO_FIT = False`, and an
8 px margin. Output frames are cropped to the rock, so their sizes vary.
The default template is `realistic`; pixel-art templates override resolution to
256 px, or 40 px for Sweetie. Set `CREATE_ASTEROIDS_ONLY = True`
to generate meshes without rendering. The script replaces its generated objects
on subsequent runs; keep unrelated models in separate Blender files.

Output is in `generated_asteroids`: open the timestamped HTML preview in a browser.
Each run produces spritesheets and animated PNGs. `TEMPLATE` selects realistic
or the included pixel-art styles; pixel-art templates set resolution, palette,
and edge processing options. Fixed `STYLE_SEED`, `SHAPE_SEED`, and `SPIN_SEED` reproduce
variations. Their default `None` values generate random variations.

Save the Blender file to retain edits to its embedded script. The external
`asteroid_generator.py` is a separate copy; edits do not synchronize automatically.
Keep the working blend in this directory so relative dependency paths resolve.
For Git tracking, save/export Blender text edits to the external script before
committing; `.blend` files are currently ignored.

## Local setup

- Source: https://github.com/Donitzo/procedural-asteroid-generator (MIT).
- `upstream/` preserves the downloaded project, textures, palettes, license,
  and attribution. Refer to its README for texture and palette credits.
- `extra_mesh_objects/` contains Extra Mesh Objects 0.4.1 from
  https://extensions.blender.org/add-ons/extra-mesh-objects/ (GPL-3.0-or-later
  per its manifest).
- `python_deps/` contains Pillow 13.0.0 for Blender's Python 3.13.
- Dependencies load only in the running Blender process, without modifying
  Blender's global installation or saved preferences.
- The local generator changes upstream float seed bounds to integers and uses
  Blender 5.3's action channel bags instead of the removed action `fcurves` API.
- Downloads, working blends, and generated output are ignored by Git. Preserve
  these local folders when moving this setup to another machine.

Verified on 2026-11-21 with Blender 5.3, using the earlier small-test settings:
generation and rendering of one random
asteroid, eight 64 x 64 px frames, completed successfully. Checked the exported
APNG dimensions/frame count, 512 x 64 spritesheet, nonempty frames, and transparent
borders. After restoring defaults, verified script syntax and saved embedded
configuration against the external script without rendering a full default batch.
Large batches and other templates have not been verified.

This is a standalone asset-authoring tool. It does not add asteroid recipes to
Universe Workshop or modify its collection, selection, or export contracts.
