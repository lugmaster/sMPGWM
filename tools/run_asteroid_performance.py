"""Isolated native benchmark of ten separated maximum-population fields."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", required=True)
    parser.add_argument("--players", type=int, choices=(5, 10), default=10)
    parser.add_argument("--fields-per-region", type=int, choices=(1, 3), default=1)
    parser.add_argument("--cycles", type=int, choices=range(0, 11), default=0)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    output = Path(args.output).resolve()
    output.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix="asteroid-native-"))
    project = staging / "project"
    shutil.copytree(root / "sMPGWM.Game", project, ignore=shutil.ignore_patterns("shader_cache", "editor", "obj"))
    fixture = project / "Scripts/Verification/AsteroidNativePerformance.cs"
    fixture.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "tools/fixtures/AsteroidNativePerformance.cs.txt", fixture)
    (project / "native.tscn").write_text('[gd_scene load_steps=2 format=3]\n[ext_resource type="Script" path="res://Scripts/Verification/AsteroidNativePerformance.cs" id="1"]\n[node name="NativeBenchmark" type="Node"]\nscript = ExtResource("1")\n')
    (project / "project.godot").write_text('config_version=5\n[application]\nconfig/name="Asteroid native benchmark"\nrun/main_scene="res://native.tscn"\n[autoload]\nConfigLoader="*res://Scripts/GameConfigSystem/ConfigLoader.cs"\nIconDefinitions="*res://Scripts/UtilitySystem/UiComponents/IconDefinitions.cs"\nModalController="*res://Scripts/UtilitySystem/UiComponents/ModalController.cs"\nDefinitionStartup="*res://Scripts/GameplayDataSystem/DefinitionStartup.cs"\n[dotnet]\nproject/assembly_name="sMPGWM"\n[rendering]\nrenderer/rendering_method="gl_compatibility"\n')
    world_file = project / "Scripts/WorldSystem/GameWorld.Asteroids.cs"
    world_text = world_file.read_text()
    world_text = world_text.replace("            else\n            {\n                foreach (var ship in _entities.Values) ValidateAsteroidClearance(ship, field.Records, field.Mining);", "            else\n            {\n                var perfCommitStart = System.Diagnostics.Stopwatch.GetTimestamp(); // TEST-SUPPORT: NATIVE-COMMIT-TIMING-001 | Tests: tools/run_asteroid_performance.py\n                foreach (var ship in _entities.Values) ValidateAsteroidClearance(ship, field.Records, field.Mining);\n                var perfValidated = System.Diagnostics.Stopwatch.GetTimestamp(); // TEST-SUPPORT: NATIVE-COMMIT-TIMING-002 | Tests: tools/run_asteroid_performance.py")
    world_text = world_text.replace("                field.Resident = true;", '                GD.Print($"NATIVE_COMMIT field={field.Descriptor.FieldId} validationMs={System.Diagnostics.Stopwatch.GetElapsedTime(perfCommitStart, perfValidated).TotalMilliseconds} publishMs={System.Diagnostics.Stopwatch.GetElapsedTime(perfValidated).TotalMilliseconds}"); // TEST-SUPPORT: NATIVE-COMMIT-TIMING-003 | Tests: tools/run_asteroid_performance.py\n                field.Resident = true;')
    world_file.write_text(world_text)
    subprocess.run(["dotnet", "build", str(project / "sMPGWM.csproj"), "-c", "Debug"], check=True)
    engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"))
    environment = dict(os.environ, APPDATA=str(staging / "userdata"), XDG_DATA_HOME=str(staging / "userdata"))
    print("Native benchmark staging:", staging, flush=True)
    with (output / "engine.log").open("w", encoding="utf-8") as log:
        result = subprocess.run([engine, "--headless", "--path", str(project), "--", str(output / "report.json"), str(args.players), str(args.fields_per_region), str(args.cycles)], env=environment, stdout=log, stderr=subprocess.STDOUT, timeout=600)
    if result.returncode or not (output / "report.json").exists():
        raise RuntimeError((output / "engine.log").read_text(encoding="utf-8", errors="replace")[-16000:])
    print((output / "report.json").read_text())


if __name__ == "__main__":
    main()
