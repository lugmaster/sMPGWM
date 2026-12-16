# Current game art board

From the repository root:

```powershell
python -m pip install -r tools/art_board/requirements.txt
python tools/art_board/generate.py
```

Requires Python 3.10+, .NET 8 SDK, and the project's Godot .NET editor. The launcher
uses `GODOT_BIN`, the local Godot 4.7.2 installation used by the graphics tests,
or `godot` on PATH. Override it explicitly when needed:

```powershell
python tools/art_board/generate.py --godot "C:\path\Godot_console.exe" --columns 12 --output artifacts/art_board/reference.png
```

`generate.cmd` accepts the same arguments. Default output:

- `artifacts/art_board/art-board.png`: one large, grouped, labeled image.
- `art-board.json`: names, source references, palettes, and relative sample paths.
- `art-board.samples/`: individual transparent images for inspection.
- `art-board.build.log`, `.import.log`, `.capture.log`: diagnostics.

The image has a dark neutral background, readable names, source references,
and celestial palette swatches. Samples fit uniform cards; they do not represent
relative world sizes. Sprites use nearest-neighbor scaling. Celestial previews use a
fixed seed of 1, frame 0, and the game's sun or directional lighting as appropriate.
Every saved celestial is included, regardless of its probability of being selected in
a generated universe. New entries in supported game catalogues appear on the next run.

## Uses the game directly

The C# exporter has a project reference to `sMPGWM.Game/sMPGWM.csproj` and is
included in the root solution. The game grants this tool access to internal APIs
through `ArtBoardAccess.cs`. This lets Rider track ordinary C# references and
lets builds catch API changes. There is no copied generator, shader adapter,
YAML parser, or atlas-unpacking implementation to keep synchronized.

Current coverage:

- All celestial definitions, using `UniversePreset.LoadDefault` and `CelestialTextureBaker`.
- All asteroid appearances, using `AsteroidCatalogueLoader` and `AsteroidImageExtractor`,
  including compound masks and packing rotations.
- Ships and item icons from the validated `GameplayCatalogueLoader` catalogues.
- Every muzzle, projectile, tracer, and impact frame from `weapon_presentations.yml`.
  The exporter uses the game's configured texture regions and sprite grids.
- Enabled procedural background layers, baked by `ParallaxMotion.BakeTile` at
  default quality with seed 1. Each layer uses the strongest alpha coverage from
  the 3x3 tiles around the origin; its chosen coordinates are labeled.

Only current supported gameplay catalogues are included. Unused source sheets,
mock art, the unused icon library, and procedural shields/tool beams are not
automatically illustrated. A newly introduced asset system needs a small exporter
integration calling that system's APIs; it does not need its generation logic copied.

Each invocation builds against current game code and stages fresh game resources
in a temporary isolated Godot project. This staging is disposable runtime input,
not a maintained source fork. It imports resources without the game's autoloads,
Steam startup, or user configuration. The tool does not modify game definitions.

Godot's headless dummy renderer cannot capture these celestial shaders. Resource import
is headless; capture uses a real graphics renderer in an offscreen unattended
window, then Pillow assembles the PNG on the CPU. A graphics-capable desktop
session is required. The board is not limited by GPU maximum texture dimensions.

The launcher fails on build, import, or capture errors instead of quietly omitting
samples, and composes the complete new board before replacing the previous PNG.
Old files in the sample folder may remain after catalogue entries are removed;
the JSON lists exactly the samples used by the current board.

## Validation

```powershell
python -m unittest discover -s tools/art_board -p "test_*.py"
```

Run the generator to verify production loaders, shaders, extraction, and composition
together. Review the PNG at full resolution; it is intentionally much larger than
a screen. Generated output stays under the ignored `artifacts` directory by default.
