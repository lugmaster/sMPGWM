"""Build the game-backed exporter, capture current assets, and compose one PNG."""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from compose import compose


TOOL = Path(__file__).resolve().parent
ROOT = TOOL.parents[1]
GAME = ROOT / "sMPGWM.Game"


def run(command, log, timeout=600):
    options = {}
    if os.name == "nt":
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        options = {"startupinfo": startup, "creationflags": subprocess.CREATE_NO_WINDOW}
    with log.open("w", encoding="utf-8") as stream:
        result = subprocess.run(command, cwd=ROOT, stdout=stream, stderr=subprocess.STDOUT,
                                timeout=timeout, **options)
    content = log.read_text(encoding="utf-8", errors="replace")
    if result.returncode or "ERROR:" in content:
        raise RuntimeError(f"Command failed; see {log}\n{content[-5000:]}")
    return content


def engine_path(configured):
    if configured:
        path = shutil.which(configured) or configured
        if not Path(path).is_file():
            raise FileNotFoundError(f"Godot executable not found: {configured}")
        return str(Path(path).resolve())
    installed = Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
    if installed.is_file():
        return str(installed)
    found = shutil.which("godot")
    if found:
        return found
    raise FileNotFoundError("Pass --godot or set GODOT_BIN to the Godot .NET editor executable.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.environ.get("GODOT_BIN"), help="Godot .NET editor executable")
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/art_board/art-board.png")
    parser.add_argument("--columns", type=int, default=8, help="Number of cards per row (2..16)")
    args = parser.parse_args()
    if not 2 <= args.columns <= 16:
        parser.error("--columns must be between 2 and 16")
    if args.output.suffix.lower() != ".png":
        parser.error("--output must have a .png extension")
    engine = engine_path(args.godot)
    output = args.output.resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    # Keep the last successful board intact until all captures and composition succeed.
    with tempfile.TemporaryDirectory(prefix="sMPGWM-art-board-") as temporary:
        staging = Path(temporary)
        print("Building exporter against the current game...", flush=True)
        run(["dotnet", "build", str(TOOL / "sMPGWM.ArtBoard.csproj"), "--nologo", "-v", "minimal"],
            output.with_suffix(".build.log"))
        for name in ("assets", "Scripts", "scenes", "addons/godot_advanced_logger"):
            shutil.copytree(GAME / name, staging / name,
                            ignore=shutil.ignore_patterns("*.import", "*.uid"))
        for name in ("project.godot", "export.gd", "ArtBoardExporter.cs"):
            shutil.copy2(TOOL / name, staging / name)
        binaries = Path(".godot/mono/temp/bin/Debug")
        shutil.copytree(TOOL / binaries, staging / binaries)
        print("Importing the game's current resources into an isolated workspace...", flush=True)
        run([engine, "--headless", "--path", str(staging), "--editor", "--import"],
            output.with_suffix(".import.log"))
        samples = staging / (output.stem + ".samples")
        samples.mkdir()
        print("Capturing game-rendered art (offscreen graphics renderer)...", flush=True)
        log = run([engine, "--path", str(staging), "--audio-driver", "Dummy",
                   "--rendering-method", "gl_compatibility", "--rendering-driver", "opengl3",
                   "--resolution", "64x64", "--position", "-32000,-32000", "--disable-vsync",
                   "--script", "res://export.gd", "--", str(samples)], output.with_suffix(".capture.log"))
        if "ART_BOARD_EXPORTED " not in log:
            raise RuntimeError("Exporter did not complete; see capture log.")
        entries = json.loads((samples / "manifest.json").read_text(encoding="utf-8-sig"))
        for entry in entries:
            entry["File"] = samples.name + "/" + entry["File"]
        manifest = staging / output.with_suffix(".json").name
        manifest.write_text(json.dumps(entries, indent=2), encoding="utf-8")
        print("Composing labeled board...", flush=True)
        assembled = staging / "art-board.png"
        dimensions = compose(manifest, assembled, columns=args.columns)
        # A sidecar maps every card to its current game definition or resource.
        shutil.copytree(samples, output.parent / samples.name, dirs_exist_ok=True)
        shutil.copy2(manifest, output.with_suffix(".json"))
        shutil.copy2(assembled, output)
        print(f"Generated {output} ({dimensions[0]} x {dimensions[1]})", flush=True)


if __name__ == "__main__":
    main()
