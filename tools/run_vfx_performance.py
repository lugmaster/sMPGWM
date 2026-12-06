"""Compare rendered Release VFX reuse against equal-work controls in isolated processes.

Effects: production pools versus freshly instantiated nodes, using the same
prepared assets and production renderer. Combat: unified weapon/tool pools plus
pooled explosions versus frozen original weapon/tool pools plus unpooled
explosions. No scenario is allowed to drop work. Each pair alternates run order.
"""

import argparse
from datetime import datetime
import hashlib
import json
import os
from pathlib import Path
import shutil
import statistics
import subprocess
import tempfile
import time


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trials", type=int, default=3)
    parser.add_argument("--frames", type=int, default=900)
    parser.add_argument("--players", type=int, nargs="+", default=[5, 10])
    parser.add_argument("--scenario", choices=["all", "effects", "combat", "weapons"], default="all")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--keep-staging", action="store_true")
    args = parser.parse_args()
    if args.trials < 1 or args.frames < 60 or any(p < 1 or p > 10 for p in args.players):
        parser.error("Require positive trials, at least 60 frames, and 1-10 players")
    root = Path(__file__).resolve().parents[1]
    game = root / "sMPGWM.Game"
    godot = Path(os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe")))
    if not godot.is_file():
        parser.error(f"Godot not found: {godot}")
    if not args.no_build:
        subprocess.run(["dotnet", "build", str(root / "sMPGWM.Tests/sMPGWM.Tests.csproj"), "-c", "Release", "--verbosity", "minimal"], cwd=root, check=True)
    output = (args.output or root / "artifacts/vfx-performance" / datetime.now().strftime("%Y%m%d-%H%M%S")).resolve()
    if output.exists():
        parser.error(f"Choose a fresh output directory: {output}")
    output.mkdir(parents=True)
    staging_parent = root / "artifacts/vfx-performance-staging"
    staging_parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix="run-", dir=staging_parent)).resolve()
    failures = []
    results = []
    try:
        for relative in ("Scripts", "scenes/vfx", "assets", "config", ".godot/imported"):
            shutil.copytree(game / relative, staging / relative)
        shutil.copy2(game / ".godot/uid_cache.bin", staging / ".godot/uid_cache.bin")
        shutil.copytree(game / ".godot/mono/temp/bin/Release", staging / ".godot/mono/temp/bin/Debug")
        (staging / "project.godot").write_text('''config_version=5
[application]
config/name="VFX performance benchmark"
run/main_scene="res://vfx_benchmark.tscn"
[autoload]
ConfigLoader="*res://Scripts/GameConfigSystem/ConfigLoader.cs"
IconDefinitions="*res://Scripts/UtilitySystem/UiComponents/IconDefinitions.cs"
ModalController="*res://Scripts/UtilitySystem/UiComponents/ModalController.cs"
DefinitionStartup="*res://Scripts/GameplayDataSystem/DefinitionStartup.cs"
[display]
window/size/viewport_width=960
window/size/viewport_height=640
[dotnet]
project/assembly_name="sMPGWM"
[rendering]
renderer/rendering_method="gl_compatibility"
''', encoding="utf-8")
        (staging / "vfx_benchmark.tscn").write_text('''[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://Scripts/UtilitySystem/Mocks/VfxBenchmarkHost.cs" id="1"]
[node name="VfxBenchmark" type="Node"]
script = ExtResource("1")
''', encoding="utf-8")
        # Definition preparation also preloads ship and UI scenes.
        for relative in ("scenes/game/game_objects", "scenes/ui"):
            shutil.copytree(game / relative, staging / relative)
        shutil.copytree(root / "sMPGWM.Tests/bin/Release/net8.0", staging / "benchmark-tests")
        assembly = staging / "benchmark-tests/sMPGWM.Tests.dll"
        hashes = {}
        for base in (game / "Scripts/VfxSystem", root / "sMPGWM.Tests/VfxSystem"):
            for path in sorted(base.glob("*.cs")):
                hashes[str(path.relative_to(root))] = hashlib.sha256(path.read_bytes()).hexdigest()
        (output / "manifest.json").write_text(json.dumps({
            "head": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip(),
            "arguments": {key: str(value) if isinstance(value, Path) else value for key, value in vars(args).items()},
            "godot": str(godot), "source_sha256": hashes,
            "tests_assembly_sha256": hashlib.sha256(assembly.read_bytes()).hexdigest(),
            "game_assembly_sha256": hashlib.sha256((staging / ".godot/mono/temp/bin/Debug/sMPGWM.dll").read_bytes()).hexdigest(),
        }, indent=2), encoding="utf-8")
        scenarios = ["effects", "combat", "weapons"] if args.scenario == "all" else [args.scenario]
        for trial in range(1, args.trials + 1):
            for players in args.players:
                for scenario in scenarios:
                    modes = ["pooled", "unpooled" if scenario == "effects" else "baseline"]
                    if trial % 2 == 0:
                        modes.reverse()
                    pair = []
                    for mode in modes:
                        directory = output / f"{scenario}-{players}p-{mode}-{trial}"
                        directory.mkdir()
                        environment = os.environ.copy()
                        environment["APPDATA"] = str(staging / "userdata" / directory.name)
                        environment["XDG_DATA_HOME"] = environment["APPDATA"]
                        command = [str(godot), "--path", str(staging), "--position", "-32000,-32000", "--resolution", "960x640", "--audio-driver", "Dummy", "--",
                                   str(assembly), str(directory / "measurements.json"), mode, str(players), scenario, str(args.frames)]
                        print(f"VFX rendered Release: {directory.name}", flush=True)
                        with (directory / "stdout.log").open("w", encoding="utf-8") as stdout, (directory / "stderr.log").open("w", encoding="utf-8") as stderr:
                            result = subprocess.run(command, cwd=staging, env=environment, stdout=stdout, stderr=stderr, timeout=120, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                        if result.returncode:
                            failures.append({"run": directory.name, "exit_code": result.returncode})
                        if (directory / "measurements.json").is_file():
                            measured = json.loads((directory / "measurements.json").read_text())
                            measured["trial"] = trial
                            results.append(measured)
                            pair.append(measured)
                        else:
                            raise RuntimeError(f"Benchmark produced no measurements: {directory}")
                    if len(pair) != 2 or pair[0]["displayed_effects_requested"] != pair[1]["displayed_effects_requested"] or any(p["drops"] for p in pair):
                        failures.append({"scenario": scenario, "players": players, "trial": trial, "error": "Unequal work or dropped effects invalidates comparison"})
                    if scenario == "effects" and len(pair) == 2 and abs(pair[0]["draw_calls"]["mean"] - pair[1]["draw_calls"]["mean"]) > .001:
                        failures.append({"scenario": scenario, "players": players, "trial": trial, "error": "Different batching invalidates the rendered comparison"})
        summary = []
        for scenario in scenarios:
            for players in args.players:
                rows = [r for r in results if r["scenario"] == scenario and r["players"] == players]
                pooled = [r for r in rows if r["mode"] == "pooled"]
                control = [r for r in rows if r["mode"] != "pooled"]
                after = statistics.median(r["vfx_cpu_ms"]["mean"] for r in pooled)
                before = statistics.median(r["vfx_cpu_ms"]["mean"] for r in control)
                summary.append({"scenario": scenario, "players": players, "median_control_mean_cpu_ms": before,
                                "median_pooled_mean_cpu_ms": after, "cpu_reduction_percent": (before - after) / before * 100,
                                "pooled_step_bytes": [r["managed_bytes_in_vfx_step"] for r in pooled],
                                "control_step_bytes": [r["managed_bytes_in_vfx_step"] for r in control],
                                "pooled_frame_p99_ms": [r["frame_ms"]["p99"] for r in pooled],
                                "control_frame_p99_ms": [r["frame_ms"]["p99"] for r in control],
                                "pooled_nodes_created": [r["created_nodes"] for r in pooled],
                                "control_nodes_created": [r["created_nodes"] for r in control]})
        (output / "summary.json").write_text(json.dumps({"comparisons": summary, "failures": failures}, indent=2), encoding="utf-8")
        print(json.dumps({"output": str(output), "comparisons": summary, "failures": failures}, indent=2))
        return 1 if failures else 0
    finally:
        if not args.keep_staging:
            if staging.parent != staging_parent.resolve():
                raise RuntimeError("Refusing cleanup outside benchmark staging parent")
            for attempt in range(3):
                try:
                    shutil.rmtree(staging)
                    break
                except OSError:
                    if attempt == 2:
                        print(f"Retained staging after cleanup race: {staging}")
                    else:
                        time.sleep(.2)


if __name__ == "__main__":
    raise SystemExit(main())
